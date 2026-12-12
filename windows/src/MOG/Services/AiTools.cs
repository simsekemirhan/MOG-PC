using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using MOG.Models;
using MOG.Views;

namespace MOG.Services;

/// <summary>
/// Gemini'nin kullanabildiği güvenli yerel işlevler. Terminal/keyfî komut YOKTUR.
/// Yalnızca izinli klasörlerde, hassas dosyalar hariç çalışır; riskli işlemler onay + geri alma ister.
/// </summary>
public static class AiTools
{
    public const string SystemPrompt =
        "Sen MOG masaüstünün yerel asistanısın. Kullanıcı Türkçe konuşur; kısa, net ve Türkçe yanıt ver. " +
        "Bilgisayar hakkında konuşurken YALNIZCA verilen işlevlerden dönen gerçek veriyi kullan; uydurma. " +
        "Dosya taşıma/yeniden adlandırma/klasör oluşturma işlevleri kullanıcıdan onay ister ve geri alınabilir. " +
        "Gruplama istenirse önce group_files ile sanal grup oluştur (dosyaları taşımaz). Hassas dosyalara erişemezsin. " +
        "Bir işlemi yaptığını yalnızca ilgili işlev başarılı döndüyse söyle.";

    private static JsonObject Fn(string name, string desc, JsonObject? props = null, params string[] required)
    {
        var o = new JsonObject
        {
            ["type"] = "function", ["name"] = name, ["description"] = desc,
            ["parameters"] = new JsonObject { ["type"] = "object", ["properties"] = props ?? new JsonObject() }
        };
        if (required.Length > 0) o["parameters"]!["required"] = new JsonArray(required.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray());
        return o;
    }
    private static JsonObject P(string type, string desc) => new() { ["type"] = type, ["description"] = desc };
    private static JsonObject Arr(string desc) => new() { ["type"] = "array", ["description"] = desc, ["items"] = new JsonObject { ["type"] = "string" } };

    public static JsonArray Declarations() => new(
        Fn("search_files", "İzinli klasörlerde dosya adı/içerik türüne göre arar. category: belgeler, görseller, videolar, müzik, arşiv, kurulum, kaldırıcı, kod.",
            new JsonObject { ["query"] = P("string", "Dosya adında geçen kelimeler"), ["category"] = P("string", "İsteğe bağlı kategori"), ["limit"] = P("integer", "En fazla sonuç (varsayılan 20)") }),
        Fn("list_games", "Bilgisayardaki algılanan oyunları, platformlarını ve boyutlarını listeler."),
        Fn("list_apps", "Yüklü uygulamaları listeler (isteğe bağlı filtre).", new JsonObject { ["query"] = P("string", "İsim filtresi") }),
        Fn("list_projects", "Algılanan yazılım/proje klasörlerini, türlerini ve sürüm ilişkilerini listeler."),
        Fn("storage_report", "Disk kapasitesi/boş alan, en büyük oyunlar ve en büyük dosyaları raporlar."),
        Fn("system_status", "CPU, RAM, disk ve MOG kaynak kullanımını döndürür."),
        Fn("list_versions", "Aynı projeye/kurulum dosyasına ait birden çok sürümü olan aileleri döndürür."),
        Fn("list_windows", "Açık pencereleri ve bulundukları monitör numarasını döndürür."),
        Fn("group_files", "Dosyaları sanal bir grupta toplar (dosyaları TAŞIMAZ).", new JsonObject { ["group_name"] = P("string", "Grup adı"), ["paths"] = Arr("Dosya yolları") }, "group_name", "paths"),
        Fn("create_folder", "İzinli bir klasörün içinde yeni klasör oluşturur (onay ister).", new JsonObject { ["parent_path"] = P("string", "Üst klasör"), ["name"] = P("string", "Klasör adı") }, "parent_path", "name"),
        Fn("rename_item", "Bir dosya/klasörü yeniden adlandırır (onay ister, geri alınabilir).", new JsonObject { ["path"] = P("string", "Mevcut yol"), ["new_name"] = P("string", "Yeni ad (yol değil)") }, "path", "new_name"),
        Fn("move_items", "Dosyaları izinli bir hedef klasöre taşır (onay ister, geri alınabilir).", new JsonObject { ["paths"] = Arr("Taşınacak yollar"), ["destination_folder"] = P("string", "Hedef klasör (yoksa oluşturulur)") }, "paths", "destination_folder"),
        Fn("open_app", "Uygulama veya oyunu adıyla başlatır.", new JsonObject { ["name"] = P("string", "Uygulama/oyun adı") }, "name"),
        Fn("move_window", "Başlığında verilen metin geçen pencereyi belirtilen monitöre taşır.", new JsonObject { ["title_contains"] = P("string", "Pencere başlığı parçası"), ["monitor_number"] = P("integer", "1'den başlayan monitör numarası") }, "title_contains", "monitor_number"),
        Fn("read_text_file", "İzinli bir metin dosyasının ilk kısmını okur. Kullanıcı ayarlarda izin vermişse ve onaylarsa çalışır; içerik Google'a gönderilir.", new JsonObject { ["path"] = P("string", "Dosya yolu") }, "path")
    );

    private static string Json(object o) => JsonSerializer.Serialize(o, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    private static string Err(string m) => Json(new { error = m });
    private static T OnUi<T>(Func<T> f) => Application.Current.Dispatcher.Invoke(f);

    public static async Task<string> ExecuteAsync(string name, JsonObject a)
    {
        var ctx = App.Ctx; var cat = ctx.Catalog;
        string S(string k) => a[k]?.ToString() ?? "";
        switch (name)
        {
            case "search_files":
            {
                int limit = Math.Clamp(a["limit"]?.GetValue<int>() ?? 20, 1, 50);
                var c = S("category").ToLowerInvariant();
                FileCategory? fc = c switch
                {
                    "belgeler" or "belge" or "document" => FileCategory.Document, "görseller" or "görsel" or "image" => FileCategory.Image, "videolar" or "video" => FileCategory.Video,
                    "müzik" or "audio" => FileCategory.Audio, "arşiv" or "archive" => FileCategory.Archive, "kurulum" or "installer" => FileCategory.Installer,
                    "kaldırıcı" or "uninstaller" => FileCategory.Uninstaller, "kod" or "code" => FileCategory.Code, _ => null
                };
                var res = cat.Index.QueryFiles(S("query"), fc == null ? null : f => f.FileCat == fc, "Date", limit);
                return Json(res.Select(f => new { f.Name, f.Path, size = f.SizeText, modified = f.Modified.ToString("yyyy-MM-dd HH:mm"), category = f.Category, f.Subtype }));
            }
            case "list_games":
                return Json(OnUi(() => cat.Games.Select(g => new { g.Name, platform = g.Source, size = g.SizeText, g.Path }).ToList()));
            case "list_apps":
            {
                var q = S("query");
                return Json(OnUi(() => cat.Apps.Where(x => q == "" || x.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(80).Select(x => new { x.Name, x.Category, x.Publisher, size = x.SizeText }).ToList()));
            }
            case "list_projects":
                return Json(cat.Index.Projects.OrderByDescending(p => p.Modified).Take(60).Select(p => new { p.Name, type = p.Subtype, category = p.Category, p.Path, versions = p.FamilyCount }));
            case "storage_report":
            {
                var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => new { d.Name, totalGB = d.TotalSize / 1073741824, freeGB = d.AvailableFreeSpace / 1073741824 }).ToList();
                var games = OnUi(() => cat.Games.OrderByDescending(g => g.SizeBytes).Take(10).Select(g => new { g.Name, size = g.SizeText }).ToList());
                var big = cat.Index.QueryFiles(null, null, "Size", 10).Select(f => new { f.Name, f.Path, size = f.SizeText });
                return Json(new { drives, largestGames = games, largestFiles = big });
            }
            case "system_status":
                return Json(OnUi(() => new { cpu = ctx.Metrics.CpuText, ram = ctx.Metrics.RamText, disk = ctx.Metrics.DiskText, mogRam = ctx.Metrics.MogRamText, mogCpu = ctx.Metrics.MogCpuText }));
            case "list_versions":
            {
                var fam = cat.Index.Projects.Where(p => p.FamilyCount > 1).GroupBy(p => p.Family).Select(g => new { family = g.Key, items = g.Select(x => x.Path) });
                var files = cat.Index.QueryFiles(null, f => f.FamilyCount > 1, "Name", 200).GroupBy(f => f.Family).Select(g => new { family = g.Key, items = g.Select(x => x.Path) });
                return Json(new { projects = fam, files });
            }
            case "list_windows":
                return Json(OnUi(() => ctx.Windows.Windows.Select(w => new { w.Title, process = w.ProcessName, monitor = (ctx.Monitors.FromWindow(w.Handle)?.Index ?? 0) + 1 }).ToList()));
            case "group_files":
            {
                var paths = (a["paths"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(PathGuard.IsAllowed).ToList() ?? new();
                if (paths.Count == 0) return Err("İzinli yol bulunamadı.");
                var g = S("group_name");
                ctx.Settings.Data.Groups[g] = paths;
                ctx.Settings.Save();
                ctx.History.Add("Group", $"Sanal grup: {g} ({paths.Count} dosya, taşınmadı)", "", "", "Gemini");
                return Json(new { ok = true, group = g, count = paths.Count, note = "Dosyalar taşınmadı; yalnızca MOG içinde gruplandı." });
            }
            case "create_folder":
            {
                var parent = S("parent_path"); var nm = S("name");
                if (!PathGuard.IsAllowed(parent) || !Directory.Exists(parent)) return Err("Üst klasör izinli değil veya yok.");
                if (nm.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return Err("Geçersiz klasör adı.");
                if (!await Dialogs.ConfirmAsync("Gemini işlem onayı", $"Gemini şu klasörü oluşturmak istiyor:\n\n{Path.Combine(parent, nm)}", "Oluştur")) return Err("Kullanıcı reddetti.");
                var p = OnUi(() => FileOps.CreateFolder(parent, nm));
                return Json(new { ok = true, path = p });
            }
            case "rename_item":
            {
                var path = S("path"); var nn = S("new_name");
                if (!PathGuard.IsAllowed(path) || (!File.Exists(path) && !Directory.Exists(path))) return Err("Yol izinli değil veya bulunamadı.");
                if (nn.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return Err("Geçersiz ad.");
                var dest = Path.Combine(Path.GetDirectoryName(path)!, nn);
                if (File.Exists(dest) || Directory.Exists(dest)) return Err("Aynı adlı öğe zaten var.");
                if (!await Dialogs.ConfirmAsync("Gemini işlem onayı", $"Yeniden adlandırılacak:\n\n{path}\n→ {nn}", "Yeniden adlandır")) return Err("Kullanıcı reddetti.");
                if (File.Exists(path)) File.Move(path, dest); else Directory.Move(path, dest);
                OnUi(() => ctx.History.Add("Rename", $"Yeniden adlandırıldı: {Path.GetFileName(path)} → {nn}", path, dest, "Gemini"));
                return Json(new { ok = true, path = dest });
            }
            case "move_items":
            {
                var paths = (a["paths"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(p => PathGuard.IsAllowed(p) && (File.Exists(p) || Directory.Exists(p))).ToList() ?? new();
                var dst = S("destination_folder");
                if (paths.Count == 0) return Err("Taşınabilir izinli öğe yok.");
                if (!PathGuard.IsAllowed(dst)) return Err("Hedef klasör izinli değil.");
                var preview = string.Join("\n", paths.Take(12).Select(p => " • " + Path.GetFileName(p))) + (paths.Count > 12 ? $"\n … +{paths.Count - 12}" : "");
                if (!await Dialogs.ConfirmAsync("Gemini işlem onayı", $"{paths.Count} öğe taşınacak:\n{preview}\n\nHedef: {dst}\n(Geri Al ile eski yerine dönebilir.)", "Taşı")) return Err("Kullanıcı reddetti.");
                Directory.CreateDirectory(dst);
                int moved = 0;
                foreach (var p in paths)
                {
                    var target = Path.Combine(dst, Path.GetFileName(p));
                    if (File.Exists(target) || Directory.Exists(target)) continue;
                    if (File.Exists(p)) File.Move(p, target); else Directory.Move(p, target);
                    var pp = p;
                    OnUi(() => ctx.History.Add("Move", $"Taşındı: {Path.GetFileName(pp)}", pp, target, "Gemini"));
                    moved++;
                }
                return Json(new { ok = true, moved, skipped = paths.Count - moved });
            }
            case "open_app":
            {
                var q = S("name");
                var it = OnUi(() => cat.Apps.Concat(cat.Games).Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Name.Length).FirstOrDefault());
                if (it == null) return Err("Eşleşen uygulama/oyun bulunamadı.");
                var ok = ShellLauncher.Launch(it);
                return Json(new { ok, launched = it.Name });
            }
            case "move_window":
            {
                var t = S("title_contains"); int mon = a["monitor_number"]?.GetValue<int>() ?? 1;
                return OnUi(() =>
                {
                    var w = ctx.Windows.Windows.FirstOrDefault(x => x.Title.Contains(t, StringComparison.OrdinalIgnoreCase));
                    if (w == null) return Err("Pencere bulunamadı.");
                    if (mon < 1 || mon > ctx.Monitors.Monitors.Count) return Err("Geçersiz monitör numarası.");
                    ctx.Windows.MoveToMonitor(w, ctx.Monitors.Monitors[mon - 1], ctx.Monitors);
                    return Json(new { ok = true, window = w.Title, monitor = mon });
                });
            }
            case "read_text_file":
            {
                var path = S("path");
                if (!ctx.Settings.Data.GeminiAllowFileContent) return Err("Dosya içeriği okuma ayarlardan kapalı. Kullanıcı Ayarlar → Gemini'den izin vermeli.");
                if (!PathGuard.IsAllowed(path) || !File.Exists(path)) return Err("Dosya izinli değil veya yok.");
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is not (".txt" or ".md" or ".csv" or ".json" or ".xml" or ".log" or ".cs" or ".js" or ".ts" or ".py" or ".html" or ".css" or ".yml" or ".yaml" or ".ini")) return Err("Yalnızca düz metin dosyaları okunabilir.");
                if (!await Dialogs.ConfirmAsync("İçerik paylaşım onayı", $"Gemini bu dosyanın ilk 6000 karakterini okumak istiyor. İçerik Google'a gönderilecek:\n\n{path}", "İzin ver")) return Err("Kullanıcı reddetti.");
                using var sr = new StreamReader(path);
                var buf = new char[6000]; int n = await sr.ReadAsync(buf, 0, buf.Length);
                return Json(new { path, content = new string(buf, 0, n) });
            }
        }
        return Err("Bilinmeyen işlev: " + name);
    }
}
