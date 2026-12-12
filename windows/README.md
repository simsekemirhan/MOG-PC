# MOG — Yapay Zekâ Destekli Windows Masaüstü

C# · .NET 8 · WPF · Win32 · MVVM. Electron/Chromium/web yok. Windows Explorer değiştirilmez veya kapatılmaz.

## Derleme

```powershell
# Gereksinimler: .NET 8 SDK, (kurulum için) Inno Setup 6
cd windows
.\build.ps1 -Version 1.0.0          # publish\MOG.exe + MOG.Watchdog.exe + dist\MOG-Setup-1.0.0.exe + portable zip
dotnet run --project src\MOG        # geliştirme
```

GitHub Actions (`.github/workflows/release.yml`): `v*` etiketi → derle → Setup.exe → Release.
Otomatik güncelleme: `src/MOG/mog.config.json` içindeki `updateRepository` değerini `kullanici/MOG` yapın.
Uygulama GitHub Releases'teki `MOG-Setup*.exe` dosyasını denetler, indirir ve `/SILENT` kurar.

## Mimari

| Katman | Dosyalar |
|---|---|
| Win32 / COM | `Native/Win32.cs`, `Native/CoreAudio.cs` (MMDevice, EndpointVolume, IPolicyConfig) |
| Masaüstü entegrasyonu | `Services/ShellIntegration.cs` (simge gizleme, görev çubuğu bayrağı, kalp atışı, acil kısayol), `Views/DesktopWindow` (HWND_BOTTOM) |
| Kurtarma | `MOG.Watchdog` — ayrı süreç; çökme/kapanma/25 sn donma → simgeleri ve görev çubuğunu geri yükler |
| Çubuklar | `Views/Bars.cs` (otomatik gizleme), `TopBarWindow`, `BottomBarWindow`, `PreviewFlyout` (DWM küçük resimler) |
| Alt+Tab | `Services/AltTabService.cs` (WH_KEYBOARD_LL), `Views/AltTabWindow` |
| Tarama | `AppScanner` (Shell AppsFolder + Registry Uninstall), `GameScanner` (Steam/Epic/Riot/Xbox/EA/Ubisoft/Battle.net/GOG), `FileIndexer` (sınıflandırma, proje algılama, sürüm ilişkilendirme, FileSystemWatcher) |
| Gemini | `GeminiService` (Interactions API, dinamik model listesi), `AiTools` (güvenli yerel işlevler), `ActionHistory` (geri alma) |
| Ayarlar | `%LOCALAPPDATA%\MOG\settings.json`; API anahtarı DPAPI ile şifreli |

## Güvenlik ve kurtarma

* Yönetici yetkisi istenmez. Windows güvenlik mekanizmalarına dokunulmaz.
* Orijinal simgeler yalnızca MOG pencereleri doğrulandıktan sonra gizlenir; Windows görev çubuğu için yalnızca "otomatik gizle" bayrağı değiştirilir.
* Acil durum: **Ctrl+Alt+Shift+M**, tepsi menüsü, `MOG.exe --restore`, veya Başlat menüsündeki "Klasik masaüstünü geri yükle".
* Gemini: terminal yetkisi yok; taşıma/adlandırma/klasör oluşturma onay ister ve geri alınabilir; hassas dosyalar hariç; dosya içeriği ancak ayarda izin + her seferinde onayla gönderilir.

## Test durumu (dürüst not)

Kod Linux üzerinde .NET 8 SDK + `EnableWindowsTargeting` ile **derlendi** (WPF/XAML dahil, hatasız) ve `dotnet publish` ile tek dosya self-contained EXE üretimi doğrulandı. Bu ortamda Windows olmadığı için **çalıştırılıp test edilemedi**. Gerçek Windows 10/11'de şunların doğrulanması gerekir:

* WPF görünümü (referans görselle piksel karşılaştırması), DPI/çoklu monitör yerleşimi, negatif koordinatlar
* Masaüstü simgelerinin gizlenmesi/geri gelmesi (özellikle Windows 11 24H2), görev çubuğu otomatik gizleme, Watchdog geri yükleme
* Alt+Tab kancası ve DWM önizlemeleri, görev çubuğu hover önizlemeleri
* Core Audio (ses seviyesi, varsayılan çıkış değiştirme — `IPolicyConfig` belgelenmemiş; başarısız olursa `ms-settings:sound` açılır)
* Wi-Fi/Bluetooth açma-kapama (WinRT Radios), SMTC medya kontrolü
* Oyun platformları (Steam/Epic/Riot/Xbox/EA/Ubisoft/Battle.net/GOG) kayıtları ve başlatma yöntemleri
* Gemini Interactions API alan adları (`steps`, `function_call`, `function_result`) ve `gemini-3.5-flash-lite` erişimi — anahtarınızla Ayarlar → Gemini'den test edin
* Inno Setup paketi ve otomatik güncelleme

## Bilinen sınırlamalar

* Bildirim zili Windows bildirim merkezini açar (başka uygulamaların bildirimlerini okumak için yayımlanmış bir API gerekir).
* Windows görev çubuğu görünür kalırsa MOG alt çubuğunun üstüne binebilir; varsayılan olarak ilk doğrulamadan sonra otomatik gizlemeye alınır.
* Ana sayfada monitör kartı **gösterilmez** (istenen kurala uyuldu); monitör yönetimi Ayarlar → Monitörler ve sağ tık menüsündedir.
* Hava durumu için Ayarlar'dan şehir seçilmelidir (Open-Meteo, anahtarsız).
