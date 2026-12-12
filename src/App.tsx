import { useState } from "react";

const tree = [
  ["windows/src/MOG", "WPF uygulaması (.NET 8, MVVM) — masaüstü, çubuklar, Alt+Tab, Gemini"],
  ["windows/src/MOG.Watchdog", "Bağımsız kurtarma süreci (çökme/donma → klasik masaüstünü geri getirir)"],
  ["windows/installer/MOG.iss", "Inno Setup betiği (Setup.exe)"],
  ["windows/build.ps1", "Yayınlama + paketleme betiği"],
  [".github/workflows/release.yml", "GitHub Actions: etiket → Setup.exe → Release"],
  ["windows/README.md", "Mimari, kurtarma, test durumu"],
];

const verified = [
  "C# / WPF / XAML kaynakları .NET 8 SDK ile hatasız derlendi",
  "Tek dosya, self-contained win-x64 yayınlama doğrulandı",
  "Çoklu monitör, DPI, bar otomatik gizleme, Alt+Tab, tarama, Gemini kodu yazıldı",
];
const needsWindows = [
  "Gerçek Windows 10/11'de açılış, masaüstü simgesi gizleme/geri alma",
  "Watchdog geri yükleme, Alt+Tab kancası, DWM önizlemeleri",
  "Core Audio, Wi-Fi/Bluetooth, oyun platformu başlatma",
  "Gemini Interactions API alanları (kendi anahtarınızla)",
  "Inno Setup paketi ve otomatik güncelleme",
];

export default function App() {
  const [copied, setCopied] = useState(false);
  const cmd = "cd windows\n.\\build.ps1 -Version 1.0.0";
  return (
    <div className="min-h-screen bg-[#080d24] text-slate-100 px-6 py-12">
      <div className="mx-auto max-w-3xl">
        <div className="flex items-center gap-4">
          <div className="h-14 w-14 rounded-2xl bg-gradient-to-br from-blue-500 to-violet-500 grid place-items-center text-2xl font-bold">M</div>
          <div>
            <h1 className="text-3xl font-semibold">MOG — yerel Windows masaüstü</h1>
            <p className="text-slate-400">Bu sayfa yalnızca teslim rehberidir. Ürün tarayıcıda değil, <b>windows/</b> klasöründeki C# / WPF kaynaklarıdır.</p>
          </div>
        </div>

        <section className="mt-8 rounded-2xl border border-indigo-400/20 bg-indigo-950/40 p-5">
          <h2 className="font-semibold mb-3">Derle ve kur (Windows)</h2>
          <pre className="rounded-lg bg-black/40 p-3 text-sm text-sky-200 overflow-x-auto">{cmd}</pre>
          <button
            className="mt-3 rounded-lg bg-blue-500/80 px-4 py-2 text-sm hover:bg-blue-500"
            onClick={() => { navigator.clipboard?.writeText(cmd); setCopied(true); setTimeout(() => setCopied(false), 1500); }}
          >{copied ? "Kopyalandı" : "Komutu kopyala"}</button>
          <p className="mt-3 text-sm text-slate-400">Çıktı: windows/dist/MOG-Setup-1.0.0.exe. Acil kurtarma: Ctrl+Alt+Shift+M veya <code>MOG.exe --restore</code>.</p>
        </section>

        <section className="mt-6 rounded-2xl border border-indigo-400/20 bg-indigo-950/40 p-5">
          <h2 className="font-semibold mb-3">Teslim edilenler</h2>
          <ul className="space-y-2 text-sm">
            {tree.map(([p, d]) => (
              <li key={p} className="flex flex-col sm:flex-row sm:gap-4"><code className="text-violet-300 sm:w-64 shrink-0">{p}</code><span className="text-slate-300">{d}</span></li>
            ))}
          </ul>
        </section>

        <div className="mt-6 grid gap-6 sm:grid-cols-2">
          <section className="rounded-2xl border border-emerald-400/20 bg-emerald-950/20 p-5">
            <h2 className="font-semibold mb-3 text-emerald-300">Doğrulananlar</h2>
            <ul className="list-disc pl-5 space-y-1.5 text-sm text-slate-300">{verified.map((v) => <li key={v}>{v}</li>)}</ul>
          </section>
          <section className="rounded-2xl border border-amber-400/20 bg-amber-950/20 p-5">
            <h2 className="font-semibold mb-3 text-amber-300">Windows'ta test edilmeli</h2>
            <ul className="list-disc pl-5 space-y-1.5 text-sm text-slate-300">{needsWindows.map((v) => <li key={v}>{v}</li>)}</ul>
          </section>
        </div>
      </div>
    </div>
  );
}
