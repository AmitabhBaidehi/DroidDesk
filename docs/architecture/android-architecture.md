# Android Architecture

## 1. Technology Stack
- **Language**: Kotlin
- **UI**: Jetpack Compose + Material 3
- **Architecture**: MVVM with `StateFlow` and Kotlin Coroutines
- **Minimum SDK**: API 26 (Android 8.0) / Target SDK: API 35

## 2. Security & Key Management
- `DeviceIdentityKeyStore` (`AndroidKeystoreIdentityManager`) generates and stores ECDSA P-256 keypairs inside **Android Keystore**.
- Private keys are non-exportable and hardware-backed on supported devices.
- `android:allowBackup="false"` is enforced in `AndroidManifest.xml` to prevent key/state extraction via ADB backups.
