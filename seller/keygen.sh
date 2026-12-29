#!/usr/bin/env bash
# 从仓库外的密钥文件生成 KeyMaterial.kt（构建期执行，产物不入库）
set -e
here="$(cd "$(dirname "$0")" && pwd)"
key="${APX_SELLER_KEY:-/home/user/.apx_seller.key}"
if [ ! -f "$key" ]; then
  echo "缺少私钥文件：$key（三行 hex：d / x / y）" >&2
  exit 1
fi
d=$(sed -n '1p' "$key" | tr -d ' \r\n')
out="$here/app/kt/com/airport/seller/KeyMaterial.kt"
cat > "$out" <<EOF
package com.airport.seller

// 由 keygen.sh 在构建时生成，含私钥，切勿提交到仓库
internal object KeyMaterial {
    const val D = "$d"
}
EOF
echo "已生成 $out"
