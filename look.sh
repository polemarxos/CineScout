P=com.polemarxos.cinescout; mkdir -p pics
for a in android/app/build/outputs/apk/debug/app-debug.apk android/app/build/outputs/apk/androidTest/debug/app-debug-androidTest.apk; do adb install -r -g $a; done
adb shell settings put system system_locales el-GR; adb logcat -c
timeout 300 adb shell am instrument -w -e class $P.DeviceTest#remoteInThePlayer $P.test/androidx.test.runner.AndroidJUnitRunner | tee out.txt | head -30
adb pull /sdcard/Android/data/$P/files/. pics || true
adb shell run-as $P cat files/logs/cinescout.log | grep -E "player|CRASH" | cut -c12-200 | tail -40
grep -q "^OK (" out.txt
