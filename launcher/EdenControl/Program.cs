using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdenControl;

internal sealed record LauncherConfig
{
    public string ClientRoot { get; init; } = "";
    public string ServerExe { get; init; } = "";
    public string ServerWorkingDir { get; init; } = "";
    public string DataDir { get; init; } = "";
    public string DotnetRoot { get; init; } = "";
    public int AdminPort { get; init; } = 26003;
    public int GamePort { get; init; } = 26000;
    public int GatewayPort { get; init; } = 26001;
    public string AdminUser { get; init; } = "LocalAdmin";
    public string CredentialFile { get; init; } = "LocalAdmin.xml";
    public string PilotName { get; init; } = "Pilot";
    public string DefaultCharacterName { get; init; } = "Cantabile";
}

internal sealed record ResolvedPaths(
    string ConfigDir,
    string ClientRoot,
    string ServerExe,
    string ServerWorkingDir,
    string DataDir,
    string DotnetRoot,
    int AdminPort,
    int GamePort,
    int GatewayPort,
    string PilotName,
    string DefaultCharacterName,
    string LogFile
);

internal static partial class Program
{
    private const uint CtrlCEvent = 0;
    private const uint MessageBoxInfo = 64u;
    private const uint MessageBoxError = 16u;

    private static readonly Dictionary<string, string> s_build3662168Hashes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["start.ini"] = "4F8216EF3873B779ACDCF414D6A061C61545FB2A489BB3288EF0CFD95B9965F0",
        ["code.ccp"] = "37FB2AF4FA0EC5C8FA320F34CD28C8B7DBF4917418336B38CBA20A7860DB0368",
        [@"bin64\exefile.exe"] = "4C33AD1B4D95C80D2D314849FF6B577A27B6D2420D3CA52641EC3A354EA3D787",
        [@"bin64\blue.dll"] = "BFC3C167D25A5BD2CFAF0EA8D60E25028E9F034380885746BCCCFB73645FC94A",
    };

    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr w, string text, string title, uint flags);

    [DllImport("kernel32")]
    private static extern bool AttachConsole(uint pid);

    [DllImport("kernel32")]
    private static extern bool FreeConsole();

    [DllImport("kernel32")]
    private static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);

    [DllImport("kernel32")]
    private static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);

    [DllImport("kernel32")]
    private static extern uint GetConsoleProcessList([Out] uint[] processList, uint processCount);

    [DllImport("kernel32")]
    private static extern bool GetExitCodeProcess(IntPtr handle, out uint exitCode);

    private static int Main(string[] args)
    {
        bool quiet = args.Contains("quiet", StringComparer.OrdinalIgnoreCase);
        string action = args.FirstOrDefault(a => !a.Equals("quiet", StringComparison.OrdinalIgnoreCase)) ?? "start";
        int code = 0;
        string msg = "";
        string logFile = Path.Combine(AppContext.BaseDirectory, "control.log");

        try
        {
            ResolvedPaths paths = ResolvePaths();
            logFile = paths.LogFile;

            if (!string.IsNullOrWhiteSpace(paths.DotnetRoot))
            {
                Environment.SetEnvironmentVariable("DOTNET_ROOT", paths.DotnetRoot);
            }
            Environment.SetEnvironmentVariable("EDEN_DATA_DIR", paths.DataDir);
            if (!string.IsNullOrWhiteSpace(paths.ClientRoot))
            {
                Environment.SetEnvironmentVariable("EDEN_CLIENT_ROOT", paths.ClientRoot);
            }
            Environment.SetEnvironmentVariable("EDEN_NO_PAUSE_ON_ERROR", "1");
            Environment.SetEnvironmentVariable("EDEN_DEFAULT_PILOT_NAME", paths.DefaultCharacterName);
            Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");

            using Mutex mutex = new(false, @"Local\EdenCNSoloControl");
            Check(mutex.WaitOne(0), "已有启动或停服操作正在进行，请稍候。");
            try
            {
                msg = Execute(action.ToLowerInvariant(), paths);
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch (Exception ex)
        {
            code = 1;
            msg = ex.Message;
        }

        try
        {
            File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {action} {code} {msg}{Environment.NewLine}", Encoding.UTF8);
        }
        catch (IOException)
        {
            // Ignore log write failure if directory is read-only.
        }

        if (!quiet && msg.Length > 0)
        {
            _ = MessageBox(IntPtr.Zero, msg, "Eden 单机版", code == 0 ? MessageBoxInfo : MessageBoxError);
        }
        return code;
    }

    private static ResolvedPaths ResolvePaths()
    {
        (string configDir, LauncherConfig config) = LoadConfig();

        string clientRoot = ResolveOptional(configDir, config.ClientRoot);
        string serverExe = ResolveServerExe(configDir, config.ServerExe);
        string serverWorkingDir = string.IsNullOrWhiteSpace(config.ServerWorkingDir)
            ? ResolveDefaultWorkingDir(configDir, serverExe)
            : ResolveOptional(configDir, config.ServerWorkingDir);
        string dataDir = string.IsNullOrWhiteSpace(config.DataDir)
            ? Path.Combine(serverWorkingDir, "data")
            : ResolveOptional(configDir, config.DataDir);
        string dotnetRoot = ResolveOptional(configDir, config.DotnetRoot);
        string pilotName = string.IsNullOrWhiteSpace(config.PilotName) ? "Pilot" : config.PilotName.Trim();
        string defaultCharacterName = string.IsNullOrWhiteSpace(config.DefaultCharacterName)
            ? "Cantabile"
            : config.DefaultCharacterName.Trim();
        int adminPort = config.AdminPort is > 0 and <= 65535 ? config.AdminPort : 26003;
        int gamePort = config.GamePort is > 0 and <= 65535 ? config.GamePort : 26000;
        int gatewayPort = config.GatewayPort is > 0 and <= 65535 ? config.GatewayPort : 26001;

        return new ResolvedPaths(
            configDir,
            clientRoot,
            serverExe,
            serverWorkingDir,
            dataDir,
            dotnetRoot,
            adminPort,
            gamePort,
            gatewayPort,
            pilotName,
            defaultCharacterName,
            Path.Combine(configDir, "control.log")
        );
    }

    private static (string ConfigDir, LauncherConfig Config) LoadConfig()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int depth = 0; depth < 5 && dir is not null; depth++, dir = dir.Parent)
        {
            foreach (
                string candidate in new[]
                {
                    Path.Combine(dir.FullName, "config.json"),
                    Path.Combine(dir.FullName, "launcher", "config.json"),
                }
            )
            {
                if (File.Exists(candidate))
                {
                    string json = File.ReadAllText(candidate, Encoding.UTF8);
                    LauncherConfig parsed = JsonSerializer.Deserialize<LauncherConfig>(json, s_jsonOptions) ?? new LauncherConfig();
                    return (Path.GetDirectoryName(candidate) ?? dir.FullName, parsed);
                }
            }
        }
        return (AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), new LauncherConfig());
    }

    private static string ResolveOptional(string baseDir, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }
        return Path.IsPathRooted(value) ? Path.GetFullPath(value) : Path.GetFullPath(Path.Combine(baseDir, value));
    }

    private static string ResolveServerExe(string configDir, string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return ResolveOptional(configDir, configured);
        }
        string[] candidates =
        [
            Path.Combine(configDir, "Server", "Eden.Server.exe"),
            Path.Combine(configDir, "..", "Server", "Eden.Server.exe"),
            Path.Combine(configDir, "src", "Eden.Server", "bin", "Release", "net10.0", "Eden.Server.exe"),
            Path.Combine(configDir, "src", "Eden.Server", "bin", "Debug", "net10.0", "Eden.Server.exe"),
            Path.Combine(configDir, "..", "src", "Eden.Server", "bin", "Release", "net10.0", "Eden.Server.exe"),
            Path.Combine(configDir, "..", "src", "Eden.Server", "bin", "Debug", "net10.0", "Eden.Server.exe"),
        ];
        foreach (string candidate in candidates)
        {
            string full = Path.GetFullPath(candidate);
            if (File.Exists(full))
            {
                return full;
            }
        }
        return Path.GetFullPath(candidates[0]);
    }

    private static string ResolveDefaultWorkingDir(string configDir, string serverExe)
    {
        string? exeDir = Path.GetDirectoryName(serverExe);
        if (!string.IsNullOrWhiteSpace(exeDir) && Directory.Exists(exeDir))
        {
            string sourceProjectDir = Path.GetFullPath(Path.Combine(exeDir, "..", "..", ".."));
            if (File.Exists(Path.Combine(sourceProjectDir, "Eden.Server.csproj")))
            {
                return sourceProjectDir;
            }
            return exeDir;
        }
        return configDir;
    }

    private static string Execute(string action, ResolvedPaths paths)
    {
        Check(File.Exists(paths.ServerExe), $"找不到服务端程序：{paths.ServerExe}");
        string gameExe = string.IsNullOrWhiteSpace(paths.ClientRoot) ? "" : Path.Combine(paths.ClientRoot, "tq", "bin64", "exefile.exe");

        Process? server = FindProcess(paths.ServerExe);

        if (action == "stop")
        {
            if (!string.IsNullOrEmpty(gameExe))
            {
                Check(FindProcess(gameExe) is null, "请先退出 EVE 游戏，再点击安全停服。");
            }
            else
            {
                Check(Process.GetProcessesByName("exefile").Length == 0, "请先退出 EVE 游戏，再点击安全停服。");
            }

            if (server is null)
            {
                return "服务端已关闭。";
            }

            var retainedHandle = server.SafeHandle;
            Check(AttachConsole((uint)server.Id), "无法连接服务端控制台。若为手动开服，请在原窗口按 Ctrl+C。");
            try
            {
                uint[] ids = new uint[8];
                uint count = GetConsoleProcessList(ids, (uint)ids.Length);
                Check(
                    count == 2
                        && ids.Take((int)count).Contains((uint)server.Id)
                        && ids.Take((int)count).Contains((uint)Environment.ProcessId),
                    "控制台与其他程序共用，请在原开服窗口按 Ctrl+C。"
                );
                Check(SetConsoleCtrlHandler(IntPtr.Zero, true) && GenerateConsoleCtrlEvent(CtrlCEvent, 0), "未能发送保存退出信号。");
                Thread.Sleep(500);
            }
            finally
            {
                _ = FreeConsole();
            }

            Check(server.WaitForExit(180000), "仍在等待停服，请勿强制结束。");
            Check(GetExitCodeProcess(retainedHandle.DangerousGetHandle(), out uint status) && status == 0, $"退出状态异常：{status}");
            return "Eden 已正常退出。";
        }

        Check(action is "play" or "start", $"未知操作：{action}");

        bool hasWorld =
            File.Exists(Path.Combine(paths.DataDir, "world.sqlite")) && File.Exists(Path.Combine(paths.DataDir, "catalog.sqlite"));

        if (action == "play")
        {
            Check(
                !string.IsNullOrWhiteSpace(paths.ClientRoot) && Directory.Exists(paths.ClientRoot),
                "请先在 config.json 或启动器配置向导中设置 EVE Build 3662168 客户端目录。"
            );
            Check(File.Exists(gameExe), $"未在客户端目录找到游戏主程序：{gameExe}");
            Check(
                File.Exists(Path.Combine(paths.ClientRoot, ".eden-client-ready")),
                "请选择已准备的独立客户端副本。请先按 README 运行 tools\\DevelopmentClient.ps1，然后在启动器中选择生成的副本目录。"
            );
            Check(hasWorld, $"数据目录缺少 world.sqlite 或 catalog.sqlite（{paths.DataDir}）。请先点击「开服」并在后台完成世界初始化。");
            Check(FindProcess(gameExe) is null, "游戏已经在运行。");
        }

        Directory.CreateDirectory(paths.DataDir);
        if (server is null)
        {
            string serverConfigPath = Path.Combine(paths.DataDir, "launcher-options.json");
            string serverConfig = JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["ListenAddress"] = "127.0.0.1",
                    ["GamePort"] = paths.GamePort,
                    ["GatewayPort"] = paths.GatewayPort,
                    ["ApiPort"] = 26002,
                    ["GameAddress"] = $"127.0.0.1:{paths.GamePort}",
                    ["GatewayAddress"] = $"http://127.0.0.1:{paths.GatewayPort}",
                },
                new JsonSerializerOptions { WriteIndented = true }
            );
            File.WriteAllText(serverConfigPath, serverConfig, new UTF8Encoding(false));
            string serverArgs = $"--config \"{serverConfigPath}\" --development-login --admin-port {paths.AdminPort}";
            server = Process.Start(
                new ProcessStartInfo(paths.ServerExe, serverArgs)
                {
                    WorkingDirectory = paths.ServerWorkingDir,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                }
            );
            Check(server is not null, "未能启动服务端进程。");
        }

        int waitPort = hasWorld ? paths.GamePort : paths.AdminPort;
        Stopwatch timer = Stopwatch.StartNew();
        while (true)
        {
            Check(!server.HasExited, "服务端启动失败。请检查端口、数据目录和运行环境。");
            if (IsListening(waitPort))
            {
                break;
            }
            Check(timer.Elapsed.TotalSeconds < 240, "开服等待超时，请稍后重试。");
            Thread.Sleep(1000);
        }

        if (action == "start")
        {
            return hasWorld ? "Eden 已开服，可点击“一键游玩”。" : "Eden 已进入初始化模式，请在管理后台完成世界创建。";
        }

        VerifyClientBuild(paths.ClientRoot);
        EnsureDefaultPortraitInstalled(paths.ConfigDir, paths.ClientRoot);

        string prepareArgs = $"--prepare-login \"{paths.ClientRoot}\" \"{paths.PilotName}\" --development-login";
        string output = RunCaptured(paths.ServerExe, prepareArgs, paths.ServerWorkingDir);
        string ticket = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Single(line => TicketRegex().IsMatch(line.Trim()))
            .Trim();

        ProcessStartInfo gameInfo = new(gameExe)
        {
            WorkingDirectory = Path.GetDirectoryName(gameExe) ?? paths.ClientRoot,
            UseShellExecute = false,
        };
        gameInfo.Environment["EVE_PUBLIC_GATEWAY_ADDRESS"] = $"127.0.0.1:{paths.GatewayPort}";
        foreach (
            string arg in new[]
            {
                "/noconsole",
                "/server:127.0.0.1",
                $"/remotefilecachefolder={Path.Combine(paths.ClientRoot, "ResFiles")}",
                "/settingsprofile=Eden",
                "/triPlatform=dx11",
                $"/ssoToken={ticket}",
            }
        )
        {
            gameInfo.ArgumentList.Add(arg);
        }

        Process? launched = Process.Start(gameInfo);
        Check(launched is not null && !launched.WaitForExit(3000), "客户端启动后立即退出。");
        return "";
    }

    private static void VerifyClientBuild(string clientRoot)
    {
        string tqDir = Path.Combine(clientRoot, "tq");
        foreach ((string relPath, string expected) in s_build3662168Hashes)
        {
            string fullPath = Path.Combine(tqDir, relPath);
            Check(File.Exists(fullPath), $"客户端缺少必要文件：{relPath}");
            using FileStream stream = File.OpenRead(fullPath);
            string actual = Convert.ToHexString(SHA256.HashData(stream));
            string pinned = relPath == "code.ccp" ? Eden.Server.Authentication.SoloHudBuild.ExpectedCode(clientRoot) ?? expected : expected;
            Check(
                string.Equals(actual, pinned, StringComparison.OrdinalIgnoreCase),
                $"客户端版本校验失败（需要 Build 3662168）：{relPath}"
            );
        }
    }

    private static void EnsureDefaultPortraitInstalled(string configDir, string clientRoot)
    {
        try
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                return;
            }
            string tqPath = Path.GetFullPath(Path.Combine(clientRoot, "tq")).TrimEnd('\\', '/');
            string cacheKey =
                tqPath
                    .ToLowerInvariant()
                    .Replace(":", "", StringComparison.Ordinal)
                    .Replace("\\", "_", StringComparison.Ordinal)
                    .Replace("/", "_", StringComparison.Ordinal)
                    .Replace(" ", "_", StringComparison.Ordinal) + "_127.0.0.1";
            string charsDir = Path.Combine(localAppData, "CCP", "EVE", cacheKey, "cache", "Pictures", "Characters");
            string marker = Path.Combine(charsDir, ".eden-default-portrait-applied");
            string target512 = Path.Combine(charsDir, "90000001_512.jpg");
            if (File.Exists(marker) || File.Exists(target512))
            {
                return;
            }
            string? source = new[]
            {
                Path.Combine(configDir, "default-portrait.jpg"),
                Path.Combine(AppContext.BaseDirectory, "default-portrait.jpg"),
                Path.Combine(AppContext.BaseDirectory, "..", "default-portrait.jpg"),
                Path.Combine(configDir, "EdenGM", "default-portrait.jpg"),
                Path.Combine(configDir, "launcher", "EdenGM", "default-portrait.jpg"),
            }
                .Select(Path.GetFullPath)
                .FirstOrDefault(File.Exists);
            if (source is null)
            {
                return;
            }
            Directory.CreateDirectory(charsDir);
            File.Copy(source, target512, overwrite: false);
            File.WriteAllText(marker, "applied", Encoding.UTF8);
        }
        catch (Exception)
        {
            // Do not block game launch if portrait seeding fails.
        }
    }

    private static string RunCaptured(string fileName, string arguments, string workingDir)
    {
        using Process? proc = Process.Start(
            new ProcessStartInfo(fileName, arguments)
            {
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }
        );
        Check(proc is not null, "无法启动本地登录准备进程。");
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        _ = stderrTask.GetAwaiter().GetResult();
        Check(proc.ExitCode == 0, "本地登录准备失败，请检查服务端与客户端版本。");
        return stdout;
    }

    private static bool IsListening(int port) =>
        IPGlobalProperties
            .GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Any(ep => ep.Address.Equals(IPAddress.Loopback) && ep.Port == port);

    private static Process? FindProcess(string exactPath)
    {
        string target = Path.GetFullPath(exactPath);
        string name = Path.GetFileNameWithoutExtension(target);
        foreach (Process candidate in Process.GetProcessesByName(name))
        {
            try
            {
                if (candidate.MainModule is { FileName: string file } && string.Equals(file, target, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }
            catch (Exception)
            {
                // Ignore processes that refuse inspection.
            }
            candidate.Dispose();
        }
        return null;
    }

    private static void Check([DoesNotReturnIf(false)] bool ok, string message)
    {
        if (!ok)
        {
            throw new InvalidOperationException(message);
        }
    }

    [GeneratedRegex(@"^eden2\.100000[12]\.[0-9]+\.[A-F0-9]+\.[A-F0-9]+$")]
    private static partial Regex TicketRegex();
}
