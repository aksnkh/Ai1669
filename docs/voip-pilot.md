# پایلوت تلفنی Ai1669

داخلی ۶۰۱ با ۶۱۰ تماس می‌گیرد. در نسخهٔ V3، Asterisk صدای WAV را حداکثر ۲۰ ثانیه و تا یک ثانیه سکوت ضبط می‌کند. اسکریپت ai1669.sh فایل را در فیلد audio به POST /api/voice-coverage روی پورت ۵۰۸۰ می‌فرستد. FFmpeg پاسخ MP3 را برای پخش به WAV تک‌کانالهٔ ۸ کیلوهرتز PCM 16-bit تبدیل می‌کند. فایل‌های هر تماس هنگام قطع پاک می‌شوند.

## اصلاح تلفظ

در مسیر Infrastructure/OpenAI فقط ورودی TTS از فرهنگ واژه‌های PersianPronunciation.cs می‌گذرد. برای افزودن واژهٔ مستقل، یک جفت املای اصلی و تلفظ به Corrections اضافه کنید. «خدمات» به «خَدَمات» تبدیل می‌شود. مدل gpt-4o-mini-tts با صدای nova و سرعت 1.18 برای فارسی معیار ایران تنظیم شده است.

آزمون آفلاین درخواست از ریشهٔ مخزن با `dotnet run --project tests/SpeechChecks` اجرا می‌شود.

## بررسی‌های باقی‌مانده روی ۶۱۰

- پس از UnknownCity، نام تهران را بگویید و پخش پاسخ Active و پایان تماس را بررسی کنید.
- سه بار پاسخ نامشخص بدهید و پایان تماس بدون ضبط چهارم را بررسی کنید.

تلفظ «خَدَمات» در تماس واقعی تأیید شد. فعلاً تمرکز روی یک تماس است.

## خوشامدگویی داخلی ۶۱۰

سلام، وقتتون بخیر. به سامانه آچار سرویس خوش اومدین. بفرمایید، از کدوم شهر تماس می‌گیرین؟

نام برند در ورودی صوتی به صورت «آچارْ سرویس» با دستور خواندن بدون کسرهٔ اضافه ارسال می‌شود. فایل قبلی باید دوباره تولید و شنیده شود.

پس از Pull، در PowerShell از ریشهٔ مخزن با همان تنظیمات Development یک بار فایل را تولید و گوش کنید. این فرمان پس از تولید فایل خارج می‌شود. برای پاسخ‌گویی به تماس، API را مثل قبل اجرا کنید.

`$env:ASPNETCORE_ENVIRONMENT="Development"; dotnet run --project src/CallCenter --no-launch-profile -- --generate-greeting "$env:TEMP\ai1669-welcome.mp3"`

`Start-Process "$env:TEMP\ai1669-welcome.mp3"`

پس از بررسی تلفظ آچار سرویس، با حساب SSH مجاز فایل را به Debian منتقل کنید. در نمونه زیر نام حساب را جایگزین کنید.

`scp "$env:TEMP\ai1669-welcome.mp3" USER@192.168.77.30:ai1669-welcome.mp3`

در Debian با دسترسی ریشه و از پوشهٔ فایل دریافتی اجرا کنید.

`ffmpeg -nostdin -y -i ai1669-welcome.mp3 -ar 8000 -ac 1 -c:a pcm_s16le ai1669-welcome.wav && install -D -m 0644 ai1669-welcome.wav /var/lib/asterisk/sounds/custom/ai1669-welcome.wav`

قبل از ویرایش از تنظیمات نسخهٔ پشتیبان بگیرید.

`cp -a /etc/asterisk/extensions.conf /etc/asterisk/extensions.conf.bak-$(date +%Y%m%d-%H%M%S)`

در مسیر ۶۱۰ بعد از Answer و پیش از برچسب شروع حلقهٔ ضبط، خط زیر را تنها یک بار قرار دهید. اگر مقصد پرش شمارهٔ اولویت است، آن را با اولویت جدید ضبط تطبیق دهید.

`same => n,Playback(/var/lib/asterisk/sounds/custom/ai1669-welcome)`

`asterisk -rx "dialplan reload"`

نصب روی سرور و تست تماس باقی است. در تماس جدید پیام باید یک بار شنیده شود و پس از UnknownCity مستقیماً ضبط تکرار شود.
