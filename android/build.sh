#!/bin/bash
# AirPort Android 构建脚本：aapt2 + kotlinc + R8 + apksigner
set -e
cd "$(dirname "$0")"

SDK=/home/user/toolchain/android-sdk
BT=$SDK/build-tools/35.0.0
JAR=$SDK/platforms/android-35/android.jar
KOTLINC=/home/user/toolchain/kotlinc/bin/kotlinc
STDLIB=/home/user/toolchain/kotlinc/lib/kotlin-stdlib.jar
JAVA=/home/user/toolchain/jdk17/bin/java
export JAVA_HOME=/home/user/toolchain/jdk17
export PATH=$JAVA_HOME/bin:$PATH

APP=app
B=build
rm -rf $B/apk $B/classes $B/ktclasses $B/dex $B/gen $B/res.zip $B/base.apk
mkdir -p $B/apk $B/classes $B/ktclasses $B/gen

# 签名证书单独存在 .keys 下（不进 git），build 目录被清掉也不会丢
mkdir -p $B
[ -f $B/airport.jks ] || cp .keys/airport.jks $B/airport.jks

echo "== 1. 资源编译 =="
$BT/aapt2 compile --dir $APP/res -o $B/res.zip

echo "== 2. 资源链接 =="
$BT/aapt2 link -o $B/base.apk \
  -I $JAR \
  --manifest $APP/AndroidManifest.xml \
  -R $B/res.zip \
  -A $APP/assets \
  --java $B/gen \
  --min-sdk-version 24 --target-sdk-version 35 \
  --version-code 1025 --version-name 1.0.24 \
  --auto-add-overlay

echo "== 3. 编译 R.java =="
javac -source 8 -target 8 -nowarn -cp $JAR -d $B/classes $B/gen/com/airport/client/R.java 2>/dev/null

echo "== 4. 编译 Kotlin =="
$KOTLINC -nowarn -cp $JAR:$B/classes -jvm-target 1.8 -d $B/ktclasses \
  $APP/kt/com/airport/client/*.kt

echo "== 5. R8 混淆 =="
rm -rf $B/dex && mkdir -p $B/dex
jar cf $B/kt.jar -C $B/ktclasses .
jar cf $B/cls.jar -C $B/classes .
$JAVA -cp $BT/lib/d8.jar com.android.tools.r8.R8 \
  --release --min-api 24 --lib $JAR \
  --pg-conf tools/proguard.pro \
  --output $B/dex \
  $B/kt.jar $B/cls.jar $STDLIB

echo "== 6. 打包 =="
cp $B/base.apk $B/unsigned.apk
cd $B/apk && rm -rf * && unzip -q -o ../unsigned.apk && cd ../..
cp -r $B/dex/* $B/apk/
mkdir -p $B/apk/lib/arm64-v8a
cp $APP/jniLibs/arm64-v8a/*.so $B/apk/lib/arm64-v8a/
cd $B/apk
rm -f ../unaligned.apk
zip -q -X -0 ../unaligned.apk resources.arsc
zip -q -X -9 -r ../unaligned.apk . -x resources.arsc
cd ../..
$BT/zipalign -f -p 4 $B/unaligned.apk $B/aligned.apk

echo "== 7. 签名 =="
$BT/apksigner sign --ks $B/airport.jks --ks-pass pass:airport2024 --key-pass pass:airport2024 \
  --ks-key-alias airport --out $B/AirPort-android.apk $B/aligned.apk
$BT/apksigner verify --print-certs $B/AirPort-android.apk | head -5
ls -lh $B/AirPort-android.apk
echo "构建完成：$B/AirPort-android.apk"
