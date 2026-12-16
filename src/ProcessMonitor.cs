using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace PokeIdleMulti;

/// <summary>
/// Só no modo --diagnostico: a cada 5 s grava a CPU e a memória de CADA processo dos navegadores (jogo e lives),
/// com a página que ele está rodando, em data\diagnostico-processos.log. Os eventos das lives (abrir, fechar,
/// checar baú…) entram no mesmo arquivo, para ligar cada pico de CPU à sua causa.
/// </summary>
static class ProcessMonitor
{
    static StreamWriter log;
    static System.Windows.Forms.Timer timer;
    static readonly Dictionary<int, TimeSpan> lastCpu = new();
    static DateTime lastAt;
    static Func<IEnumerable<(string Name, CoreWebView2Environment Env)>> envs;
    static bool busy;

    public static string LogPath => Path.Combine(AppState.DataDir, "diagnostico-processos.log");

    public static void Start(Func<IEnumerable<(string Name, CoreWebView2Environment Env)>> environments)
    {
        if (!Program.Diagnostic || timer != null) return;
        envs = environments;
        try
        {
            Directory.CreateDirectory(AppState.DataDir);
            log = new StreamWriter(LogPath, append: false) { AutoFlush = true };
            log.WriteLine($"# início {DateTime.Now:yyyy-MM-dd HH:mm:ss} | núcleos: {Environment.ProcessorCount}");
            log.WriteLine("# hora\tnavegador\tpid\ttipo\tcpu%\tmemMB\tpágina");
        }
        catch { return; }
        lastAt = DateTime.Now;
        timer = new System.Windows.Forms.Timer { Interval = 5000 };
        timer.Tick += async (_, _) => await SampleAsync();
        timer.Start();
    }

    /// <summary>Linha de evento (ex.: "live aberta twitch:canal conta2").</summary>
    public static void Event(string text)
    {
        if (log == null) return;
        try { log.WriteLine($"{DateTime.Now:HH:mm:ss}\tEVENTO\t{text}"); } catch { }
    }

    static async Task SampleAsync()
    {
        if (busy || log == null) return;
        busy = true;
        try
        {
            var now = DateTime.Now;
            double wall = (now - lastAt).TotalSeconds * Environment.ProcessorCount;
            lastAt = now;
            var seen = new HashSet<int>();
            var lines = new List<string>();

            void Add(string browser, int pid, string kind, string page)
            {
                if (!seen.Add(pid)) return;
                try
                {
                    using var p = Process.GetProcessById(pid);
                    var cpu = p.TotalProcessorTime;
                    double pct = lastCpu.TryGetValue(pid, out var before) && wall > 0
                        ? (cpu - before).TotalSeconds * 100 / wall
                        : 0;
                    lastCpu[pid] = cpu;
                    lines.Add($"{now:HH:mm:ss}\t{browser}\t{pid}\t{kind}\t{pct:0.0}\t{p.PrivateMemorySize64 / 1048576}\t{page}");
                }
                catch { }
            }

            Add("app", Environment.ProcessId, "App", "");
            foreach (var (name, env) in envs())
            {
                if (env == null) continue;
                try
                {
                    foreach (var info in await env.GetProcessExtendedInfosAsync())
                    {
                        var pages = info.AssociatedFrameInfos?
                            .Select(f => Short(f.Source)).Where(s => s.Length > 0).Distinct().ToList() ?? new();
                        Add(name, info.ProcessInfo.ProcessId, info.ProcessInfo.Kind.ToString(), string.Join(" | ", pages));
                    }
                }
                catch { }
            }
            foreach (var l in lines) log.WriteLine(l);
            foreach (var pid in lastCpu.Keys.Where(k => !seen.Contains(k)).ToList()) lastCpu.Remove(pid);
        }
        catch { }
        finally { busy = false; }
    }

    static string Short(string url)
    {
        if (string.IsNullOrEmpty(url) || url == "about:blank") return "";
        var u = url.Split('?')[0];
        return u.Length > 90 ? u[..90] : u;
    }
}
