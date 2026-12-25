package com.airport.client

import android.content.Context

/** 反编译防护：签名校验与常量隐藏都在原生层完成 */
object Guard {
    init {
        System.loadLibrary("guard")
    }

    external fun checkSign(sig: ByteArray): Boolean
    external fun sourceCount(): Int
    external fun source(index: Int): String?
    external fun deviceTag(): String?

    @Suppress("DEPRECATION")
    fun verify(ctx: Context): Boolean {
        return try {
            val pm = ctx.packageManager
            val pkg = ctx.packageName
            var bytes = ByteArray(0)
            if (android.os.Build.VERSION.SDK_INT >= 28) {
                val info = pm.getPackageInfo(pkg, android.content.pm.PackageManager.GET_SIGNING_CERTIFICATES)
                val si = info.signingInfo
                val arr = if (si != null && si.hasMultipleSigners()) si.apkContentsSigners else si?.signingCertificateHistory
                if (arr != null && arr.isNotEmpty()) bytes = arr[0].toByteArray()
            } else {
                val info = pm.getPackageInfo(pkg, android.content.pm.PackageManager.GET_SIGNATURES)
                val arr = info.signatures
                if (arr != null && arr.isNotEmpty()) bytes = arr[0].toByteArray()
            }
            checkSign(bytes)
        } catch (e: Throwable) {
            false
        }
    }
}
