# Android Installation & Release Signing

1. Set signing environment variables (never commit keystores or passwords):
   - `DROIDDESK_KEYSTORE_PATH`
   - `DROIDDESK_KEYSTORE_PASSWORD`
   - `DROIDDESK_KEY_ALIAS`
   - `DROIDDESK_KEY_PASSWORD`
2. Build release APK: `.\gradlew.bat assembleRelease --no-daemon`
3. Install: `adb install -r app/build/outputs/apk/release/app-release.apk`
