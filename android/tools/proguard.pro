-keep class com.airport.client.Tunnel { *; }
-keep class com.airport.client.Guard { *; }
-keep class com.airport.client.MainActivity { *; }
-keep class com.airport.client.AirportService { *; }
-keep class com.airport.client.FetchService { *; }
-keep class com.airport.client.FetchHub { *; }
-keep class com.airport.client.FetchHub$* { *; }
-keep class com.airport.client.Fetch$Cb { *; }
-keep class com.airport.client.SpeedTest { *; }
-keep class com.airport.client.SpeedTest$* { *; }
-keep class com.airport.client.SpeedTestService { *; }
-keep class com.airport.client.Rules { *; }
-keep class com.airport.client.Pay { *; }
-keep class com.airport.client.Theme { *; }
-keep class com.airport.client.Prefs { *; }
-keep class com.airport.client.Nodes { *; }
-keep class com.airport.client.Sub { *; }
-keep class com.airport.client.Kernel { *; }
-keep class com.airport.client.Node { *; }
-keepattributes *Annotation*
-allowaccessmodification
-repackageclasses 'ap'
-assumenosideeffects class android.util.Log {
    public static *** d(...);
    public static *** w(...);
    public static *** e(...);
    public static *** i(...);
}
-dontwarn org.jetbrains.annotations.**
-dontwarn kotlin.**
-dontwarn kotlinx.**
