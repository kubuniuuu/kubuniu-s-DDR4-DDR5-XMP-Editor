using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace KubuniusXmpEditor;

/// <summary>
/// Downloads and installs PawnIO (namazso/PawnIO.Setup) and its signed modules (namazso/PawnIO.Modules)
/// from the official GitHub releases.
/// </summary>
public static class PawnIoSetup
{
    private const string SetupRepo = "namazso/PawnIO.Setup";
    private const string ModulesRepo = "namazso/PawnIO.Modules";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("KubuniusXmpEditor/1.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    /// <summary>Folder for downloaded modules (always writable, unlike Program Files).</summary>
    public static string ModulesDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KubuniusXmpEditor", "PawnIO");

    /// <summary>Downloads PawnIO_setup.exe and runs it silently (asks for UAC). Returns when the installer has finished.</summary>
    public static async Task InstallAsync(IProgress<string>? progress = null)
    {
        progress?.Report("Looking for the latest PawnIO release…");
        var assets = await LatestAssetsAsync(SetupRepo);
        var exes = assets.Where(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToList();
        var exe = exes.FirstOrDefault(a => a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase)) ?? exes.FirstOrDefault()
            ?? throw new PawnIoException("The PawnIO release has no installer (.exe) to download.");

        string dir = Path.Combine(Path.GetTempPath(), "KubuniusXmpEditor");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, exe.Name);

        progress?.Report($"Downloading {exe.Name}…");
        await DownloadAsync(exe.Url, file);

        progress?.Report("Installing PawnIO…");
        Process? p;
        try
        {
            p = Process.Start(new ProcessStartInfo(file, "-install -silent")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new PawnIoException("The installation was cancelled (administrator rights were not granted).");
        }
        if (p is null) throw new PawnIoException("The PawnIO installer did not start.");

        await p.WaitForExitAsync();
        if (p.ExitCode != 0)
            throw new PawnIoException($"The PawnIO installer finished with error code {p.ExitCode}.");
        PawnIo.ResetLibrary();
    }

    /// <summary>Makes sure the module blob is available; downloads it from PawnIO.Modules if needed.</summary>
    public static async Task EnsureModuleAsync(string module, IProgress<string>? progress = null)
    {
        if (PawnIo.HasModule(module)) return;
        string fileName = module + ".bin";

        progress?.Report("Looking for the latest PawnIO modules…");
        var assets = await LatestAssetsAsync(ModulesRepo);
        Directory.CreateDirectory(ModulesDir);
        string target = Path.Combine(ModulesDir, fileName);

        var direct = assets.FirstOrDefault(a => a.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        if (direct is not null)
        {
            progress?.Report($"Downloading {fileName}…");
            await DownloadAsync(direct.Url, target);
            return;
        }

        foreach (var zip in assets.Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
        {
            progress?.Report($"Downloading {zip.Name}…");
            string tmp = Path.Combine(Path.GetTempPath(), "KubuniusXmpEditor", zip.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
            await DownloadAsync(zip.Url, tmp);

            using (var archive = ZipFile.OpenRead(tmp))
            {
                var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase));
                if (entry is not null)
                {
                    entry.ExtractToFile(target, overwrite: true);
                    TryDelete(tmp);
                    return;
                }
            }
            TryDelete(tmp);
        }
        throw new PawnIoException($"{fileName} was not found in the latest PawnIO.Modules release.");
    }

    // ---- GitHub helpers --------------------------------------------------------
    private sealed record Asset(string Name, string Url);

    private static async Task<List<Asset>> LatestAssetsAsync(string repo)
    {
        string json;
        try
        {
            json = await Http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest");
        }
        catch (Exception ex)
        {
            throw new PawnIoException($"Cannot reach GitHub ({repo}): {ex.Message}");
        }

        using var doc = JsonDocument.Parse(json);
        var list = new List<Asset>();
        if (doc.RootElement.TryGetProperty("assets", out var assets))
        {
            foreach (var a in assets.EnumerateArray())
            {
                string? name = a.GetProperty("name").GetString();
                string? url = a.GetProperty("browser_download_url").GetString();
                if (name is not null && url is not null) list.Add(new Asset(name, url));
            }
        }
        if (list.Count == 0) throw new PawnIoException($"The latest {repo} release has no files to download.");
        return list;
    }

    private static async Task DownloadAsync(string url, string file)
    {
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            string part = file + ".part";
            await using (var fs = File.Create(part))
                await resp.Content.CopyToAsync(fs);
            File.Move(part, file, overwrite: true);
        }
        catch (Exception ex) when (ex is not PawnIoException)
        {
            throw new PawnIoException($"Download failed ({Path.GetFileName(file)}): {ex.Message}");
        }
    }

    private static void TryDelete(string f)
    {
        try { File.Delete(f); } catch { /* ignore */ }
    }
}
