# AirPort 商家助手：R8 混淆规则
-keep class com.airport.seller.SellerActivity { *; }
-keep class com.airport.seller.Wire { *; }
-keep class com.airport.seller.Wire$* { *; }
-keep class com.airport.seller.Pay { *; }
-keepattributes *Annotation*
-allowaccessmodification
-repackageclasses 'ap'
-assumenosideeffects class android.util.Log {
    public static *** d(...);
    public static *** w(...);
    public static *** e(...);
    public static *** i(...);
}
-dontwarn kotlin.**
-dontwarn org.jetbrains.annotations.**
