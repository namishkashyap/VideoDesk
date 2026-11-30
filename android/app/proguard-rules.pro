# youtubedl-android reads its own classes and GitHub responses with Jackson (reflection).
-keep class com.yausername.** { *; }
-keep class com.fasterxml.jackson.** { *; }
-keepattributes *Annotation*, Signature, InnerClasses, EnclosingMethod
-dontwarn com.fasterxml.jackson.**
# It unpacks Python with Apache Commons Compress, which creates its zip "extra field" classes by reflection
# (stripping them crashes the first start with "class ... is not a concrete class").
-keep class org.apache.commons.compress.** { *; }
-keep class org.apache.commons.io.** { *; }
-dontwarn org.apache.commons.**
-dontwarn java.beans.**
-dontwarn org.w3c.dom.bootstrap.**

# The player page calls back into the app through this interface.
-keepclassmembers class app.videodesk.ui.PlayerBridge {
    @android.webkit.JavascriptInterface <methods>;
}

# kotlinx.serialization: keep generated serializers of the app's stored classes.
-keepclassmembers @kotlinx.serialization.Serializable class app.videodesk.** {
    *** Companion;
    kotlinx.serialization.KSerializer serializer(...);
}
-keep,includedescriptorclasses class app.videodesk.**$$serializer { *; }
