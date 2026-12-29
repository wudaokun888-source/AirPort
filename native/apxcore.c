/*
 * apxcore.dll —— AirPort 本机授权内核（Windows x64，纯 C，不依赖 .NET）
 *
 * 目的：把「密钥 + 判定」从托管代码搬到这里，托管层（AirPort.exe）只做转发。
 *   · 激活码 HMAC 密钥、ECDSA 公钥、授权仓 AES/HMAC 主密钥都不再出现在 IL 里
 *   · 会员判定、免费额度（每日 2 次获取 / 单次 30 分钟）、时钟回拨检测都在这里做
 *   · 自身 exe 的完整性（SHA-256 + ECDSA 签名槽）也在这里验，改过 IL 直接判死
 *
 * 编译：x86_64-w64-mingw32-gcc -O2 -s -shared -o apxcore.dll apxcore.c -lbcrypt -ladvapi32
 */

#include <windows.h>
#include <bcrypt.h>
#include <sddl.h>
#include <stdlib.h>
#include <string.h>
#include <stdio.h>

#ifndef NT_SUCCESS
#define NT_SUCCESS(s) (((NTSTATUS)(s)) >= 0)
#endif

#define EXPORT __declspec(dllexport)

/* ---------- 常量（混淆后存放，运行时还原） ---------- */

/* 激活码 HMAC 密钥：Vip.K ^ 0x5A */
static const unsigned char K_ENC[32] = {
    141, 43, 218, 32, 96, 10, 144, 210, 214, 59, 145, 92, 123, 221, 66, 165,
    137, 46, 137, 156, 105, 203, 34, 195, 180, 173, 234, 179, 182, 212, 146, 179
};

/* 授权仓主密钥材料（三段异或还原 16 字节） */
static const unsigned char P1[16] = { 0x6B, 0x2E, 0x91, 0xC4, 0x07, 0x5A, 0xD8, 0x33, 0xAE, 0x1F, 0x74, 0xE2, 0x49, 0x80, 0xBD, 0x12 };
static const unsigned char P2[16] = { 0xF3, 0x58, 0x26, 0x9C, 0x61, 0xDA, 0x0B, 0x87, 0x3D, 0xE5, 0x42, 0x7F, 0x18, 0xB4, 0x6D, 0xA9 };
static const unsigned char P3[16] = { 0x1C, 0x8F, 0x45, 0xB2, 0x6E, 0x03, 0x97, 0xDA, 0x28, 0x71, 0xCE, 0x36, 0x8B, 0x54, 0xE0, 0x9D };

/* ECDSA P-256 公钥（X||Y），按 4 字节一组与 0xA7 异或 */
static const unsigned char PUB_ENC[64] = {
    0xE9, 0x70, 0x49, 0x1F, 0x4C, 0x7A, 0xE9, 0xD0, 0xBA, 0xA3, 0xF2, 0xC5, 0x84, 0xBC, 0xCF, 0x5E,
    0x65, 0xBF, 0x81, 0xCB, 0xD3, 0xC4, 0x67, 0xE7, 0x56, 0xC6, 0x00, 0xD9, 0xB3, 0xC0, 0x0E, 0xA9,
    0xA1, 0x5A, 0x75, 0x1B, 0x4A, 0xF2, 0x81, 0xA5, 0x02, 0xBD, 0x63, 0x0C, 0x6D, 0xA0, 0xC6, 0x95,
    0x56, 0xBC, 0xFA, 0x41, 0xCA, 0xF9, 0x06, 0xC6, 0x25, 0x2B, 0x71, 0x7E, 0x62, 0x00, 0xD5, 0x54
};

/* ECDSA P-256 公钥 base64：TtfuuOvdTncdBFViIxto+cIYJmx0Y8BA8WGnfhRnqQ4G/dK87VUmAqUaxKvKB2Ey8Rtd5m1eoWGCjNbZxady8w==
 * 上面 PUB_ENC 是它的每个字节 +0xA7（异或 0xA7 即可还原），使用时逐字节 ^0xA7 */
#define PUB_XOR 0xA7

#define FREE_FETCH_PER_DAY 2
#define FREE_PROXY_MINUTES 30
#define LIFETIME_MS 4102444800000LL
#define TIMED_EPOCH 1767225600000LL

/* ---------- 小工具 ---------- */

static void zcopy(void* dst, const void* src, size_t n) { memcpy(dst, src, n); }
static void secure_zero(void* p, size_t n) { volatile unsigned char* q = (volatile unsigned char*)p; while (n--) *q++ = 0; }

static long long now_ms(void)
{
    FILETIME ft;
    ULONGLONG t;
    GetSystemTimeAsFileTime(&ft);
    t = ((ULONGLONG)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
    return (long long)(t / 10000ULL) - 11644473600000LL;
}

static int b64_decode(const char* s, unsigned char* out, int cap)
{
    static const char tbl[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    int v = -1, bits = 0, n = 0;
    if (!s) return 0;
    for (; *s; s++) {
        if (*s == '=' || *s == '\0') break;
        const char* p = strchr(tbl, *s);
        if (!p) continue;
        v = (v < 0) ? (int)(p - tbl) : ((v << 6) | (int)(p - tbl)) & 0xFFFFFF;
        bits += 6;
        if (bits >= 8) {
            bits -= 8;
            if (n >= cap) return n;
            out[n++] = (unsigned char)((v >> bits) & 0xFF);
            v &= (1 << bits) - 1;
        }
    }
    return n;
}

static void hex_lower(const unsigned char* in, int n, char* out)
{
    static const char hx[] = "0123456789abcdef";
    for (int i = 0; i < n; i++) { out[i * 2] = hx[in[i] >> 4]; out[i * 2 + 1] = hx[in[i] & 15]; }
    out[n * 2] = 0;
}

/* ---------- BCrypt 封装 ---------- */

typedef struct { BCRYPT_ALG_HANDLE alg; unsigned char* obj; DWORD objlen; } hctx;

static int hash_open(hctx* c, LPCWSTR algid, int hmac)
{
    DWORD cb = 0, dw = 0;
    c->alg = NULL; c->obj = NULL; c->objlen = 0;
    if (!NT_SUCCESS(BCryptOpenAlgorithmProvider(&c->alg, algid, NULL, hmac ? BCRYPT_ALG_HANDLE_HMAC_FLAG : 0))) return 0;
    if (!NT_SUCCESS(BCryptGetProperty(c->alg, BCRYPT_OBJECT_LENGTH, (PUCHAR)&cb, sizeof(cb), &dw, 0))) return 0;
    c->objlen = cb;
    c->obj = (unsigned char*)malloc(cb);
    return c->obj != NULL;
}

static int hash_run(const hctx* c, const unsigned char* key, int keylen,
                    const unsigned char* data, int datalen, unsigned char* out, int outlen)
{
    BCRYPT_HASH_HANDLE h = NULL;
    DWORD got = 0;
    if (!NT_SUCCESS(BCryptCreateHash(c->alg, &h, c->obj, c->objlen, (PUCHAR)key, (ULONG)keylen, 0))) return 0;
    int ok = NT_SUCCESS(BCryptHashData(h, (PUCHAR)data, (ULONG)datalen, 0))
          && NT_SUCCESS(BCryptFinishHash(h, out, (ULONG)outlen, 0));
    BCryptDestroyHash(h);
    return ok;
}

static int sha256(const unsigned char* d, int n, unsigned char* out)
{
    hctx c;
    if (!hash_open(&c, BCRYPT_SHA256_ALGORITHM, 0)) return 0;
    int ok = hash_run(&c, NULL, 0, d, n, out, 32);
    free(c.obj); BCryptCloseAlgorithmProvider(c.alg, 0);
    return ok;
}

static int hmac256(const unsigned char* key, int keylen, const unsigned char* d, int n, unsigned char* out)
{
    hctx c;
    if (!hash_open(&c, BCRYPT_SHA256_ALGORITHM, 1)) return 0;
    int ok = hash_run(&c, key, keylen, d, n, out, 32);
    free(c.obj); BCryptCloseAlgorithmProvider(c.alg, 0);
    return ok;
}

/* AES-256 单块（ECB，自己做 CBC 链接，便于精确控制 PKCS7） */
static int aes_open(BCRYPT_ALG_HANDLE* alg, BCRYPT_KEY_HANDLE* key, const unsigned char* k)
{
    DWORD dw = 0;
    *alg = NULL; *key = NULL;
    if (!NT_SUCCESS(BCryptOpenAlgorithmProvider(alg, BCRYPT_AES_ALGORITHM, NULL, 0))) return 0;
    if (!NT_SUCCESS(BCryptSetProperty(*alg, BCRYPT_CHAINING_MODE, (PUCHAR)BCRYPT_CHAIN_MODE_ECB,
                                      sizeof(BCRYPT_CHAIN_MODE_ECB), 0))) return 0;
    if (!NT_SUCCESS(BCryptGenerateSymmetricKey(*alg, key, NULL, 0, (PUCHAR)k, 32, 0))) return 0;
    dw = 0; (void)dw;
    return 1;
}

static int aes_block(BCRYPT_KEY_HANDLE key, int enc, const unsigned char* in, unsigned char* out)
{
    ULONG got = 0;
    NTSTATUS st = enc
        ? BCryptEncrypt(key, (PUCHAR)in, 16, NULL, NULL, 0, out, 16, &got, 0)
        : BCryptDecrypt(key, (PUCHAR)in, 16, NULL, NULL, 0, out, 16, &got, 0);
    return NT_SUCCESS(st) && got == 16;
}

static int aes_cbc(int enc, const unsigned char* key32, const unsigned char* iv16,
                   const unsigned char* in, int n, unsigned char* out, int* outlen);

/* PKCS7 + CBC，一次跑完（n 必须是 16 的倍数；解密后去掉填充） */
static int aes_cbc(int enc, const unsigned char* key32, const unsigned char* iv16,
                   const unsigned char* in, int n, unsigned char* out, int* outlen)
{
    BCRYPT_ALG_HANDLE alg = NULL; BCRYPT_KEY_HANDLE key = NULL;
    unsigned char prev[16], blk[16], tmp[16];
    int i, off = 0;
    if (!aes_open(&alg, &key, key32)) return 0;
    zcopy(prev, iv16, 16);
    if (enc) {
        for (i = 0; i < n; i += 16) {
            for (int j = 0; j < 16; j++) tmp[j] = in[i + j] ^ prev[j];
            if (!aes_block(key, 1, tmp, blk)) { BCryptDestroyKey(key); BCryptCloseAlgorithmProvider(alg, 0); return 0; }
            zcopy(out + off, blk, 16); zcopy(prev, blk, 16); off += 16;
        }
        *outlen = off;
    } else {
        for (i = 0; i < n; i += 16) {
            if (!aes_block(key, 0, in + i, blk)) { BCryptDestroyKey(key); BCryptCloseAlgorithmProvider(alg, 0); return 0; }
            for (int j = 0; j < 16; j++) out[off + j] = blk[j] ^ prev[j];
            zcopy(prev, in + i, 16); off += 16;
        }
        int pad = out[off - 1];
        if (pad < 1 || pad > 16) { BCryptDestroyKey(key); BCryptCloseAlgorithmProvider(alg, 0); return 0; }
        *outlen = off - pad;
    }
    BCryptDestroyKey(key);
    BCryptCloseAlgorithmProvider(alg, 0);
    return 1;
}

/* ---------- ECDSA 验签 ---------- */

static int ecdsa_verify(const unsigned char* hash32, const unsigned char* sig64)
{
    static const unsigned char magic_le[4] = { 0x45, 0x43, 0x53, 0x31 }; /* BCRYPT_ECDSA_PUBLIC_P256_MAGIC */
    unsigned char blob[8 + 64];
    unsigned char pub[64];
    BCRYPT_ALG_HANDLE alg = NULL;
    BCRYPT_KEY_HANDLE key = NULL;
    NTSTATUS st;
    int ok = 0;

    for (int i = 0; i < 64; i++) pub[i] = (unsigned char)(PUB_ENC[i] ^ PUB_XOR);

    zcopy(blob, magic_le, 4);
    blob[4] = 32; blob[5] = 0; blob[6] = 0; blob[7] = 0;
    zcopy(blob + 8, pub, 32);
    zcopy(blob + 40, pub + 32, 32);

    if (!NT_SUCCESS(BCryptOpenAlgorithmProvider(&alg, BCRYPT_ECDSA_P256_ALGORITHM, NULL, 0))) return 0;
    if (NT_SUCCESS(BCryptImportKeyPair(alg, NULL, BCRYPT_ECCPUBLIC_BLOB, &key, blob, sizeof(blob), 0))) {
        st = BCryptVerifySignature(key, NULL, (PUCHAR)hash32, 32, (PUCHAR)sig64, 64, 0);
        ok = NT_SUCCESS(st);
        BCryptDestroyKey(key);
    }
    BCryptCloseAlgorithmProvider(alg, 0);
    secure_zero(pub, sizeof(pub));
    return ok;
}

/* ---------- 设备派生：MachineGuid + 用户 SID ---------- */

static int machine_guid(wchar_t* out, int cap)
{
    HKEY k;
    DWORD type = 0, cb = (DWORD)(cap * sizeof(wchar_t));
    out[0] = 0;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Microsoft\\Cryptography", 0, KEY_READ | KEY_WOW64_64KEY, &k) != ERROR_SUCCESS)
        if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Microsoft\\Cryptography", 0, KEY_READ, &k) != ERROR_SUCCESS)
            return 0;
    LONG r = RegQueryValueExW(k, L"MachineGuid", NULL, &type, (LPBYTE)out, &cb);
    RegCloseKey(k);
    if (r != ERROR_SUCCESS || type != REG_SZ) { out[0] = 0; return 0; }
    out[cap - 1] = 0;
    return 1;
}

static int user_sid(wchar_t* out, int cap)
{
    HANDLE tok = NULL;
    TOKEN_USER* tu = NULL;
    DWORD len = 0;
    int ok = 0;
    out[0] = 0;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &tok)) return 0;
    GetTokenInformation(tok, TokenUser, NULL, 0, &len);
    if (len == 0) { CloseHandle(tok); return 0; }
    tu = (TOKEN_USER*)malloc(len);
    if (tu && GetTokenInformation(tok, TokenUser, tu, len, &len)) {
        LPWSTR s = NULL;
        if (ConvertSidToStringSidW(tu->User.Sid, &s) && s) {
            wcsncpy(out, s, cap - 1); out[cap - 1] = 0;
            LocalFree(s); ok = 1;
        }
    }
    free(tu);
    CloseHandle(tok);
    return ok;
}

/* 授权仓密钥 = HMAC-SHA256(master16, "apv1|" + guid + "|" + sid)，UTF-8 */
static int vault_key(unsigned char* key32)
{
    unsigned char master[16];
    wchar_t guid[128], sid[256];
    char seed[640];
    int n = 0;
    for (int i = 0; i < 16; i++) master[i] = (unsigned char)(P1[i] ^ P2[(i * 5) % 16] ^ P3[(i * 11) % 16]);
    machine_guid(guid, 128);
    user_sid(sid, 256);
    n = snprintf(seed, sizeof(seed), "apv1|");
    /* guid/sid 转 UTF-8 */
    {
        char g8[256] = { 0 }, s8[512] = { 0 };
        WideCharToMultiByte(CP_UTF8, 0, guid, -1, g8, sizeof(g8) - 1, NULL, NULL);
        WideCharToMultiByte(CP_UTF8, 0, sid, -1, s8, sizeof(s8) - 1, NULL, NULL);
        n = snprintf(seed, sizeof(seed), "apv1|%s|%s", g8, s8);
        secure_zero(g8, sizeof(g8)); secure_zero(s8, sizeof(s8));
    }
    int ok = hmac256(master, 16, (const unsigned char*)seed, n, key32);
    secure_zero(master, sizeof(master));
    secure_zero(seed, sizeof(seed));
    return ok;
}

/* ---------- 上下文与状态 ---------- */

typedef struct {
    int ready;
    int tampered;       /* 存档在但打不开 / 时钟回拨 */
    int intact;         /* exe 完整性 */
    int hardened;       /* 无反调试命中 */
    wchar_t dir[MAX_PATH];
    wchar_t dat[MAX_PATH];
    /* 解析出来的状态 */
    long long until, rev, proxystart, maxseen;
    int fetches;
    char day[24];
    char plan[64];
    char usecode[128];
    char paytxn[128];
    int loaded;
} apx_ctx;

static apx_ctx G;

static void state_defaults(void)
{
    SYSTEMTIME st;
    G.until = 0; G.rev = 0; G.proxystart = 0; G.maxseen = 0;
    G.fetches = 0;
    GetLocalTime(&st);
    snprintf(G.day, sizeof(G.day), "%04d%02d%02d", st.wYear, st.wMonth, st.wDay);
    G.plan[0] = 0; G.usecode[0] = 0; G.paytxn[0] = 0;
    G.loaded = 1;
}

static void parse_state(const char* t, int n)
{
    int i = 0;
    state_defaults();
    G.until = 0; G.rev = 0; G.proxystart = 0; G.maxseen = 0; G.fetches = 0;
    while (i < n) {
        int j = i;
        while (j < n && t[j] != '\n' && t[j] != '\r') j++;
        /* 一行 k=v */
        int eq = -1;
        for (int k = i; k < j; k++) if (t[k] == '=') { eq = k; break; }
        if (eq > i) {
            int kl = eq - i, vl = j - eq - 1;
            const char* v = t + eq + 1;
            char num[64];
            if (vl > 0 && vl < (int)sizeof(num)) {
                zcopy(num, v, vl); num[vl] = 0;
            } else num[0] = 0;
#define IS(name) (kl == (int)strlen(name) && !strncmp(t + i, name, kl))
            if (IS("until")) G.until = _strtoi64(num, NULL, 10);
            else if (IS("plan")) { int c = vl < (int)sizeof(G.plan) - 1 ? vl : (int)sizeof(G.plan) - 1; zcopy(G.plan, v, c); G.plan[c] = 0; }
            else if (IS("rev")) G.rev = _strtoi64(num, NULL, 10);
            else if (IS("usecode")) { int c = vl < (int)sizeof(G.usecode) - 1 ? vl : (int)sizeof(G.usecode) - 1; zcopy(G.usecode, v, c); G.usecode[c] = 0; }
            else if (IS("paytxn")) { int c = vl < (int)sizeof(G.paytxn) - 1 ? vl : (int)sizeof(G.paytxn) - 1; zcopy(G.paytxn, v, c); G.paytxn[c] = 0; }
            else if (IS("day")) { int c = vl < (int)sizeof(G.day) - 1 ? vl : (int)sizeof(G.day) - 1; zcopy(G.day, v, c); G.day[c] = 0; }
            else if (IS("fetches")) G.fetches = atoi(num);
            else if (IS("proxystart")) G.proxystart = _strtoi64(num, NULL, 10);
            else if (IS("maxseen")) G.maxseen = _strtoi64(num, NULL, 10);
#undef IS
        }
        i = j + 1;
        if (j < n && t[j] == '\r') i++;
    }
    /* 时间回拨：存档里见过的最大时间比现在还大一天以上 */
    long long now = now_ms();
    if (G.maxseen > now + 86400000LL) {
        G.tampered = 1;
        G.until = 0; G.plan[0] = 0; G.fetches = FREE_FETCH_PER_DAY; G.proxystart = 0;
    }
    if (G.until > 0 && G.until <= now) { G.until = 0; G.plan[0] = 0; }
}

static int seal_state(const char* plain, int n, unsigned char* out, int* outlen)
{
    unsigned char key[32], iv[16];
    unsigned char* ct = NULL;
    unsigned char tag[32];
    unsigned char* mac = NULL;
    int ctlen = 0, ok = 0, padlen;
    int total;

    if (!vault_key(key)) return 0;
    if (!NT_SUCCESS(BCryptGenRandom(NULL, iv, 16, BCRYPT_USE_SYSTEM_PREFERRED_RNG))) { secure_zero(key, 32); return 0; }

    padlen = 16 - (n % 16);
    int padded = n + padlen;
    unsigned char* buf = (unsigned char*)malloc(padded);
    ct = (unsigned char*)malloc(padded);
    mac = (unsigned char*)malloc(16 + padded);
    if (!buf || !ct || !mac) goto done;

    zcopy(buf, plain, n);
    for (int i = 0; i < padlen; i++) buf[n + i] = (unsigned char)padlen;
    if (!aes_cbc(1, key, iv, buf, padded, ct, &ctlen)) goto done;

    zcopy(mac, iv, 16);
    zcopy(mac + 16, ct, ctlen);
    if (!hmac256(key, 32, mac, 16 + ctlen, tag)) goto done;

    zcopy(out, "APV1", 4);
    zcopy(out + 4, iv, 16);
    zcopy(out + 20, ct, ctlen);
    zcopy(out + 20 + ctlen, tag, 32);
    total = 4 + 16 + ctlen + 32;
    *outlen = total;
    ok = 1;

done:
    if (buf) { secure_zero(buf, padded); free(buf); }
    if (ct) free(ct);
    if (mac) free(mac);
    secure_zero(key, 32);
    return ok;
}

static int open_state(const unsigned char* blob, int n, char** plain, int* plen)
{
    unsigned char key[32], tag[32];
    unsigned char* mac = NULL;
    int ctlen, ok = 0, outlen = 0;
    unsigned char* out = NULL;
    *plain = NULL; *plen = 0;

    if (!blob || n < 4 + 16 + 32 + 16) return 0;
    if (memcmp(blob, "APV1", 4) != 0) return 0;
    if (!vault_key(key)) return 0;
    ctlen = n - 4 - 16 - 32;
    mac = (unsigned char*)malloc(16 + ctlen);
    out = (unsigned char*)malloc(ctlen);
    if (!mac || !out) goto done;
    zcopy(mac, blob + 4, 16);
    zcopy(mac + 16, blob + 20, ctlen);
    if (!hmac256(key, 32, mac, 16 + ctlen, tag)) goto done;
    {
        int diff = 0;
        for (int i = 0; i < 32; i++) diff |= tag[i] ^ blob[n - 32 + i];
        if (diff) goto done;
    }
    if (!aes_cbc(0, key, blob + 4, blob + 20, ctlen, out, &outlen)) goto done;
    *plain = (char*)out;
    *plen = outlen;
    out = NULL;
    ok = 1;

done:
    if (mac) free(mac);
    if (out) free(out);
    secure_zero(key, 32);
    return ok;
}

static int read_state_text(char** plain, int* plen)
{
    unsigned char* a = NULL;
    unsigned char* b = NULL;
    DWORD an = 0, bn = 0;
    char* pa = NULL; int lan = 0;
    char* pb = NULL; int lbn = 0;
    HKEY k;
    DWORD type = 0, cb = 0;
    *plain = NULL; *plen = 0;

    HANDLE f = CreateFileW(G.dat, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_EXISTING, 0, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        LARGE_INTEGER sz;
        if (GetFileSizeEx(f, &sz) && sz.QuadPart > 0 && sz.QuadPart < (1 << 20)) {
            an = (DWORD)sz.QuadPart;
            a = (unsigned char*)malloc(an);
            DWORD got = 0;
            if (a && ReadFile(f, a, an, &got, NULL)) an = got; else { free(a); a = NULL; an = 0; }
        }
        CloseHandle(f);
    }
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\AirPort", 0, KEY_READ, &k) == ERROR_SUCCESS) {
        if (RegQueryValueExW(k, L"vipstate", NULL, &type, NULL, &cb) == ERROR_SUCCESS && type == REG_BINARY && cb > 0 && cb < (1 << 20)) {
            b = (unsigned char*)malloc(cb);
            if (b && RegQueryValueExW(k, L"vipstate", NULL, &type, b, &cb) == ERROR_SUCCESS) bn = cb;
            else { free(b); b = NULL; bn = 0; }
        }
        RegCloseKey(k);
    }

    if (a) { if (!open_state(a, (int)an, &pa, &lan)) pa = NULL; }
    if (b) { if (!open_state(b, (int)bn, &pb, &lbn)) pb = NULL; }
    if (a) free(a);
    if (b) free(b);

    char* best = NULL; int bestlen = 0;
    if (pa && pb) { if (lan >= lbn) { best = pa; bestlen = lan; free(pb); } else { best = pb; bestlen = lbn; free(pa); } }
    else if (pa) { best = pa; bestlen = lan; }
    else if (pb) { best = pb; bestlen = lbn; }

    if (best) { *plain = best; *plen = bestlen; }
    return best != NULL;
}

static int state_exists(void)
{
    if (GetFileAttributesW(G.dat) != INVALID_FILE_ATTRIBUTES) return 1;
    HKEY k;
    int there = 0;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\AirPort", 0, KEY_READ, &k) == ERROR_SUCCESS) {
        there = RegQueryValueExW(k, L"vipstate", NULL, NULL, NULL, NULL) == ERROR_SUCCESS;
        RegCloseKey(k);
    }
    return there;
}

static int write_state_blob(const unsigned char* blob, int n)
{
    int ok = 0;
    HANDLE f;
    DWORD wrote = 0;
    HKEY k;

    f = CreateFileW(G.dat, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        if (WriteFile(f, blob, (DWORD)n, &wrote, NULL) && wrote == (DWORD)n) ok = 1;
        CloseHandle(f);
    }
    if (RegCreateKeyExW(HKEY_CURRENT_USER, L"Software\\AirPort", 0, NULL, 0, KEY_WRITE, NULL, &k, NULL) == ERROR_SUCCESS) {
        RegSetValueExW(k, L"vipstate", 0, REG_BINARY, blob, (DWORD)n);
        RegCloseKey(k);
    }
    return ok;
}

/* 把结构化状态写回（同时刷新内存里的副本） */
static int flush_state(char** outText, int* outLen)
{
    char* t = NULL;
    int n = 0;
    unsigned char blob[8192];
    int blen = 0;
    long long now = now_ms();

    if (now > G.maxseen) G.maxseen = now;

    t = (char*)malloc(2048);
    if (!t) return 0;
    n = snprintf(t, 2048,
        "until=%lld\nplan=%s\nrev=%lld\nusecode=%s\npaytxn=%s\nday=%s\nfetches=%d\nproxystart=%lld\nmaxseen=%lld\n",
        G.until, G.plan, G.rev, G.usecode, G.paytxn, G.day, G.fetches, G.proxystart, G.maxseen);
    if (n <= 0 || n >= 2048) { free(t); return 0; }

    if (!seal_state(t, n, blob, &blen)) { free(t); return 0; }
    write_state_blob(blob, blen);
    if (outText) *outText = t; else free(t);
    if (outLen) *outLen = n;
    return 1;
}

/* ---------- 反调试 ---------- */

typedef NTSTATUS(WINAPI* NtQIP)(HANDLE, ULONG, PVOID, ULONG, PULONG);

static int debugger_present(void)
{
    if (IsDebuggerPresent()) return 1;
    BOOL remote = FALSE;
    if (CheckRemoteDebuggerPresent(GetCurrentProcess(), &remote) && remote) return 1;
    HMODULE nt = GetModuleHandleW(L"ntdll.dll");
    if (nt) {
        NtQIP fn = (NtQIP)GetProcAddress(nt, "NtQueryInformationProcess");
        if (fn) {
            ULONG_PTR port = 0;
            ULONG len = 0;
            if (fn(GetCurrentProcess(), 7 /*ProcessDebugPort*/, &port, sizeof(port), &len) >= 0 && port != 0) return 1;
        }
    }
    return 0;
}

/* ---------- exe 完整性 ---------- */

static int exe_intact(void)
{
    wchar_t path[MAX_PATH];
    HANDLE f;
    DWORD size = 0, got = 0;
    unsigned char* data = NULL;
    unsigned char* copy = NULL;
    unsigned char hash[32] = { 0 };
    char canon[96];
    char hex[65];
    char sigbuf[128];
    unsigned char sig[64];
    int slot = -1, ok = 0;
    const char* mark = "APXSIG#a91f2c:";
    const int marklen = 14, slotlen = 88;

    if (!GetModuleFileNameW(NULL, path, MAX_PATH)) return 0;
    f = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_EXISTING, 0, NULL);
    if (f == INVALID_HANDLE_VALUE) return 0;
    size = GetFileSize(f, NULL);
    if (size == 0 || size > (DWORD)(512 << 20)) { CloseHandle(f); return 0; }
    data = (unsigned char*)malloc(size);
    if (!data) { CloseHandle(f); return 0; }
    if (!ReadFile(f, data, size, &got, NULL) || got != size) { CloseHandle(f); free(data); return 0; }
    CloseHandle(f);

    /* 找 UTF-16 标记 + 88 位 base64 槽 */
    for (DWORD at = 0; at + (DWORD)(marklen * 2) + slotlen * 2 <= size; at++) {
        if (data[at] != (unsigned char)mark[0] || data[at + 1] != 0) continue;
        int hit = 1;
        for (int i = 1; i < marklen; i++) {
            if (data[at + i * 2] != (unsigned char)mark[i] || data[at + i * 2 + 1] != 0) { hit = 0; break; }
        }
        if (!hit) continue;
        DWORD p = at + marklen * 2;
        int good = 1;
        for (int i = 0; i < slotlen; i++) {
            unsigned char c = data[p + i * 2];
            if (data[p + i * 2 + 1] != 0) { good = 0; break; }
            int isb64 = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/' || c == '=';
            if (!isb64) { good = 0; break; }
            sigbuf[i] = (char)c;
        }
        if (!good) continue;
        sigbuf[slotlen] = 0;
        slot = (int)p;
        break;
    }
    if (slot < 0) { free(data); return 0; }
    {
        int allA = 1;
        for (int i = 0; i < slotlen; i++) if (sigbuf[i] != 'A') { allA = 0; break; }
        if (allA) { free(data); return 0; }  /* 未签名 */
    }

    copy = (unsigned char*)malloc(size);
    if (!copy) { free(data); return 0; }
    zcopy(copy, data, size);
    memset(copy + slot, 0, slotlen * 2);
    if (sha256(copy, (int)size, hash)) {
        hex_lower(hash, 32, hex);
        snprintf(canon, sizeof(canon), "APEXE|%s", hex);
        /* 与 signexe 对齐：签的是 SHA256("APEXE|<hex>")，不是文件摘要本身 */
        if (b64_decode(sigbuf, sig, 64) == 64) {
            unsigned char canon_hash[32];
            if (sha256((const unsigned char*)canon, (int)strlen(canon), canon_hash))
                ok = ecdsa_verify(canon_hash, sig);
        }
    }
    secure_zero(sig, sizeof(sig));
    free(copy);
    free(data);
    return ok;
}

/* ---------- 派生值 ---------- */

static void act_key(unsigned char* k)
{
    for (int i = 0; i < 32; i++) k[i] = (unsigned char)(K_ENC[i] ^ 0x5A);
}

static int today_key(char* out, int cap)
{
    SYSTEMTIME st;
    GetLocalTime(&st);
    return snprintf(out, cap, "%04d%02d%02d", st.wYear, st.wMonth, st.wDay);
}

static int is_vip_now(void)
{
    if (!G.ready) return 0;
    if (!G.intact || !G.hardened || G.tampered) return 0;
    if (G.rev > 0) return 0;
    return G.until > now_ms();
}

static void refresh_day(void)
{
    char d[24];
    today_key(d, sizeof(d));
    if (strcmp(d, G.day) != 0) {
        zcopy(G.day, d, strlen(d) + 1);
        G.fetches = 0;
    }
}

/* ---------- 导出 ---------- */

EXPORT int apx_init(const wchar_t* dataDir)
{
    memset(&G, 0, sizeof(G));
    state_defaults();
    if (dataDir) {
        wcsncpy(G.dir, dataDir, MAX_PATH - 1);
        _snwprintf(G.dat, MAX_PATH, L"%s\\vip.dat", dataDir);
    }
    G.hardened = debugger_present() ? 0 : 1;
    G.intact = exe_intact();
    G.tampered = 0;

    char* plain = NULL; int n = 0;
    if (read_state_text(&plain, &n)) {
        parse_state(plain, n);
        G.loaded = 1;
        free(plain);
    } else if (state_exists()) {
        G.tampered = 1;
        G.until = 0; G.plan[0] = 0; G.rev = 0;
        G.fetches = FREE_FETCH_PER_DAY; G.proxystart = 0;
    }
    G.ready = 1;
    return 1;
}

EXPORT int apx_ready(void) { return G.ready; }
EXPORT int apx_intact(void) { return G.intact; }
EXPORT int apx_hardened(void) { return G.hardened; }
EXPORT int apx_tampered(void) { return G.tampered; }
EXPORT int apx_gate_ok(void) { return is_vip_now() ? 1 : 0; }
EXPORT long long apx_until(void) { return G.until; }
EXPORT long long apx_revoked_at(void) { return G.rev; }
EXPORT int apx_fetch_count(void) { return G.fetches; }
EXPORT long long apx_max_seen(void) { return G.maxseen; }
EXPORT long long apx_proxy_start(void) { return G.proxystart; }

EXPORT int apx_plan_name(char* buf, int cap)
{
    int n = (int)strlen(G.plan);
    if (!buf || cap <= 0) return n;
    int c = n < cap - 1 ? n : cap - 1;
    zcopy(buf, G.plan, c);
    buf[c] = 0;
    return n;
}

/* 存档解密后交给托管层显示（只读副本） */
EXPORT int apx_state_read(unsigned char* buf, int cap)
{
    char* plain = NULL; int n = 0;
    if (!G.ready) return 0;
    if (!read_state_text(&plain, &n)) return 0;
    if (n > cap) n = cap;
    zcopy(buf, plain, n);
    free(plain);
    return n;
}

/* 托管层写回（覆盖保存） */
EXPORT int apx_state_write(const unsigned char* buf, int len)
{
    if (!G.ready || !buf || len <= 0) return 0;
    parse_state((const char*)buf, len);
    return flush_state(NULL, NULL);
}

/* 激活码：返回到期时间戳（毫秒），0 表示无效 */
EXPORT long long apx_verify_code(const char* code, const char* dev)
{
    static const char ALPHA[] = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    unsigned char key[32], mac[32];
    char msg[128];
    char want[13];
    char c16[32];
    int i, len = 0;

    if (!code || !dev) return 0;
    for (const char* p = code; *p && len < 16; p++) {
        char ch = *p;
        if (ch >= 'a' && ch <= 'z') ch = (char)(ch - 32);
        if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) c16[len++] = ch;
    }
    if (len != 16) return 0;
    c16[16] = 0;

    char dv[64];
    int dl = 0;
    for (const char* p = dev; *p && dl < 63; p++) {
        char ch = *p;
        if (ch >= 'a' && ch <= 'z') ch = (char)(ch - 32);
        dv[dl++] = ch;
    }
    dv[dl] = 0;

    act_key(key);
    int digits = 1;
    for (i = 0; i < 4; i++) if (c16[i] < '0' || c16[i] > '9') { digits = 0; break; }

    if (digits) {
        snprintf(msg, sizeof(msg), "v3|%s|%.4s", dv, c16);
        hmac256(key, 32, (const unsigned char*)msg, (int)strlen(msg), mac);
        /* base32，取前 12 字符 */
        {
            int idx = 0, bits = 0;
            unsigned int bufv = 0;
            for (i = 0; i < 32 && idx < 12; i++) {
                bufv = (bufv << 8) | mac[i];
                bits += 8;
                while (bits >= 5 && idx < 12) { want[idx++] = ALPHA[(bufv >> (bits - 5)) & 0x1F]; bits -= 5; }
            }
            want[idx] = 0;
        }
        secure_zero(key, 32);
        if (!strncmp(c16 + 4, want, 12)) return LIFETIME_MS;
        return 0;
    }

    snprintf(msg, sizeof(msg), "v4|%s|%.4s", dv, c16);
    hmac256(key, 32, (const unsigned char*)msg, (int)strlen(msg), mac);
    {
        int idx = 0, bits = 0;
        unsigned int bufv = 0;
        for (i = 0; i < 32 && idx < 12; i++) {
            bufv = (bufv << 8) | mac[i];
            bits += 8;
            while (bits >= 5 && idx < 12) { want[idx++] = ALPHA[(bufv >> (bits - 5)) & 0x1F]; bits -= 5; }
        }
        want[idx] = 0;
    }
    secure_zero(key, 32);
    if (strncmp(c16 + 4, want, 12)) return 0;
    {
        int h = 0;
        for (i = 0; i < 4; i++) {
            const char* p = strchr(ALPHA, c16[i]);
            if (!p) return 0;
            h = (h << 5) | (int)(p - ALPHA);
        }
        if (h <= 0) return 0;
        return TIMED_EPOCH + (long long)h * 3600000LL;
    }
}

/* 通用签名校验：canonical(UTF-8) + base64(P1363) */
EXPORT int apx_verify_sig(const unsigned char* canon, int canonLen, const char* sigB64)
{
    unsigned char hash[32], sig[64];
    if (!canon || canonLen <= 0 || !sigB64) return 0;
    if (b64_decode(sigB64, sig, 64) != 64) return 0;
    if (!sha256(canon, canonLen, hash)) return 0;
    return ecdsa_verify(hash, sig) ? 1 : 0;
}

/* 今日还能获取几次（会员返回 INT_MAX） */
EXPORT int apx_fetch_left(void)
{
    if (!G.ready) return 0;
    if (is_vip_now()) return 0x7FFFFFFF;
    int d = 0;
    {
        char t[24];
        today_key(t, sizeof(t));
        d = strcmp(t, G.day) != 0;
    }
    if (d) return FREE_FETCH_PER_DAY;
    int left = FREE_FETCH_PER_DAY - G.fetches;
    return left > 0 ? left : 0;
}

EXPORT int apx_note_fetch(void)
{
    if (!G.ready) return 0;
    refresh_day();
    if (is_vip_now()) return 0x7FFFFFFF;
    G.fetches++;
    flush_state(NULL, NULL);
    return apx_fetch_left();
}

EXPORT int apx_force_save(void) { return flush_state(NULL, NULL) ? 1 : 0; }

/* 开始代理：返回本次允许的秒数（会员 -1 表示不限） */
EXPORT int apx_proxy_begin(void)
{
    if (!G.ready) return 0;
    if (is_vip_now()) return -1;
    G.proxystart = now_ms();
    flush_state(NULL, NULL);
    return FREE_PROXY_MINUTES * 60;
}

EXPORT long long apx_proxy_elapsed_ms(void)
{
    if (G.proxystart <= 0) return 0;
    long long d = now_ms() - G.proxystart;
    return d > 0 ? d : 0;
}

EXPORT int apx_proxy_end(void)
{
    if (!G.ready) return 0;
    G.proxystart = 0;
    flush_state(NULL, NULL);
    return 1;
}

/* 会员/撤销状态变更后，托管层直接写 state 文件，native 重新解析即可 */
EXPORT int apx_reload(void)
{
    char* plain = NULL; int n = 0;
    if (!G.ready) return 0;
    if (read_state_text(&plain, &n)) { parse_state(plain, n); free(plain); return 1; }
    return 0;
}

EXPORT int apx_self_test(void)
{
    /* 用固定向量验一遍，确认本机 CNG 路径没走偏：通过返回 1 */
    const char* canon = "GR|APX4-7Q2M-9KDL|年会员|1767225600000|1798500000000";
    const char* sig = "pKe/nllTIgsfX44fr0QIdK5oNy0IdikBuuBsDwzRXRwHcSlF4LY0Z40XuFDddQqX1DCblb4YZ3eFoolBEXq7ww==";
    return apx_verify_sig((const unsigned char*)canon, (int)strlen(canon), sig);
}

BOOL WINAPI DllMain(HINSTANCE h, DWORD reason, LPVOID r)
{
    (void)h; (void)r;
    if (reason == DLL_PROCESS_DETACH) {
        secure_zero(G.plan, sizeof(G.plan));
        secure_zero(G.usecode, sizeof(G.usecode));
    }
    return TRUE;
}

/* ---- 临时调试导出 ---- */
EXPORT int apx_dbg_ecdsa(const unsigned char* hash32, const char* sigB64)
{
    static const unsigned char magic_le[4] = { 0x45, 0x43, 0x53, 0x31 };
    unsigned char blob[8 + 64], pub[64], sig[64];
    BCRYPT_ALG_HANDLE alg = NULL;
    BCRYPT_KEY_HANDLE key = NULL;
    NTSTATUS st;
    for (int i = 0; i < 64; i++) pub[i] = (unsigned char)(PUB_ENC[i] ^ PUB_XOR);
    zcopy(blob, magic_le, 4);
    blob[4] = 32; blob[5] = 0; blob[6] = 0; blob[7] = 0;
    zcopy(blob + 8, pub, 32);
    zcopy(blob + 40, pub + 32, 32);
    if (b64_decode(sigB64, sig, 64) != 64) return 1;
    st = BCryptOpenAlgorithmProvider(&alg, BCRYPT_ECDSA_P256_ALGORITHM, NULL, 0);
    if (!NT_SUCCESS(st)) return 2;
    st = BCryptImportKeyPair(alg, NULL, BCRYPT_ECCPUBLIC_BLOB, &key, blob, sizeof(blob), 0);
    if (!NT_SUCCESS(st)) { BCryptCloseAlgorithmProvider(alg, 0); return 3; }
    st = BCryptVerifySignature(key, NULL, (PUCHAR)hash32, 32, (PUCHAR)sig, 64, 0);
    BCryptDestroyKey(key);
    BCryptCloseAlgorithmProvider(alg, 0);
    return NT_SUCCESS(st) ? 5 : 4;
}

EXPORT int apx_dbg_pub(unsigned char* out64)
{
    for (int i = 0; i < 64; i++) out64[i] = (unsigned char)(PUB_ENC[i] ^ PUB_XOR);
    return 1;
}

EXPORT int apx_dbg_sha(const unsigned char* d, int n, unsigned char* out32)
{
    return sha256(d, n, out32) ? 1 : 0;
}

EXPORT int apx_dbg_b64(const char* s, unsigned char* out, int cap)
{
    return b64_decode(s, out, cap);
}

EXPORT int apx_dbg_ecdsa_raw(const unsigned char* hash32, const unsigned char* sig64)
{
    static const unsigned char magic_le[4] = { 0x45, 0x43, 0x53, 0x31 };
    unsigned char blob[8 + 64], pub[64];
    BCRYPT_ALG_HANDLE alg = NULL;
    BCRYPT_KEY_HANDLE key = NULL;
    NTSTATUS st;
    for (int i = 0; i < 64; i++) pub[i] = (unsigned char)(PUB_ENC[i] ^ PUB_XOR);
    zcopy(blob, magic_le, 4);
    blob[4] = 32; blob[5] = 0; blob[6] = 0; blob[7] = 0;
    zcopy(blob + 8, pub, 32);
    zcopy(blob + 40, pub + 32, 32);
    st = BCryptOpenAlgorithmProvider(&alg, BCRYPT_ECDSA_P256_ALGORITHM, NULL, 0);
    if (!NT_SUCCESS(st)) return 2;
    st = BCryptImportKeyPair(alg, NULL, BCRYPT_ECCPUBLIC_BLOB, &key, blob, sizeof(blob), 0);
    if (!NT_SUCCESS(st)) { BCryptCloseAlgorithmProvider(alg, 0); return 3; }
    st = BCryptVerifySignature(key, NULL, (PUCHAR)hash32, 32, (PUCHAR)sig64, 64, 0);
    BCryptDestroyKey(key);
    BCryptCloseAlgorithmProvider(alg, 0);
    return NT_SUCCESS(st) ? 5 : 4;
}
