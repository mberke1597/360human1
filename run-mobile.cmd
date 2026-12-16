@echo off
rem Builds the 360human Android app and runs it on the emulator or a connected phone.
rem Before running this script, start the API and the emulator:
rem   1) run-demo.cmd                       (API on http://localhost:5080)
rem   2) emulator -avd human360_api35       (Android SDK emulator; or start it from Android Studio)
rem The emulator reaches the laptop at http://10.0.2.2:5080. See README "Run the mobile app".
rem Debug build only: cleartext HTTP is allowed in Debug and blocked in Release.
setlocal
cd /d "%~dp0"

set "ANDROID_SDK=%LOCALAPPDATA%\Android\Sdk"
if not exist "%ANDROID_SDK%\platform-tools" goto no_sdk

rem Use the newest JDK 21 from the Eclipse Adoptium install (the folder name carries the build number).
set "JAVA_SDK="
for /d %%J in ("C:\Program Files\Eclipse Adoptium\jdk-21*") do set "JAVA_SDK=%%~fJ"
if not defined JAVA_SDK goto no_jdk

echo Android SDK: %ANDROID_SDK%
echo JDK 21:       %JAVA_SDK%
dotnet build src\Human360.Mobile -t:Run -f net10.0-android -p:AndroidSdkDirectory="%ANDROID_SDK%" -p:JavaSdkDirectory="%JAVA_SDK%"
goto end

:no_sdk
echo Android SDK not found at %ANDROID_SDK%
echo Install it with Android Studio, or the Android SDK command-line tools, then try again.
exit /b 1

:no_jdk
echo JDK 21 not found under C:\Program Files\Eclipse Adoptium
echo Install Temurin 21 (Eclipse Adoptium), then try again.
exit /b 1

:end
endlocal
