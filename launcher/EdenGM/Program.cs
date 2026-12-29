using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace EdenGM;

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

internal static class LauncherPaths
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    internal static (string ConfigPath, LauncherConfig Config, bool Exists) Load()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int depth = 0; depth < 5 && dir is not null; depth++, dir = dir.Parent)
        {
            foreach (string candidate in new[]
            {
                Path.Combine(dir.FullName, "config.json"),
                Path.Combine(dir.FullName, "launcher", "config.json"),
            })
            {
                if (File.Exists(candidate))
                {
                    string json = File.ReadAllText(candidate, Encoding.UTF8);
                    LauncherConfig parsed = JsonSerializer.Deserialize<LauncherConfig>(json, JsonOptions) ?? new LauncherConfig();
                    return (candidate, parsed, true);
                }
            }
        }
        return (Path.Combine(AppContext.BaseDirectory, "config.json"), new LauncherConfig(), false);
    }

    internal static string ResolveOptional(string baseDir, string value) =>
        string.IsNullOrWhiteSpace(value)
            ? ""
            : Path.IsPathRooted(value)
                ? Path.GetFullPath(value)
                : Path.GetFullPath(Path.Combine(baseDir, value));

    internal static string CompactPath(string baseDir, string value)
    {
        string full = Path.GetFullPath(value);
        string relative = Path.GetRelativePath(Path.GetFullPath(baseDir), full);
        return relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? full
            : relative;
    }

    internal static string ResolveControlExe(string configDir)
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "Control", "EdenControl.exe"),
            Path.Combine(baseDir, "EdenControl.exe"),
            Path.Combine(configDir, "Control", "EdenControl.exe"),
            Path.Combine(configDir, "EdenControl", "bin", "Release", "net10.0", "EdenControl.exe"),
            Path.Combine(configDir, "EdenControl", "bin", "Debug", "net10.0", "EdenControl.exe"),
            Path.Combine(configDir, "launcher", "EdenControl", "bin", "Release", "net10.0", "EdenControl.exe"),
            Path.Combine(configDir, "launcher", "EdenControl", "bin", "Debug", "net10.0", "EdenControl.exe"),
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

    internal static string ResolveServerExe(string configDir, LauncherConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.ServerExe))
        {
            return ResolveOptional(configDir, config.ServerExe);
        }
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "Server", "Eden.Server.exe"),
            Path.Combine(configDir, "Server", "Eden.Server.exe"),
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

    internal static string ResolveDataDir(string configDir, string serverExe, LauncherConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.DataDir))
        {
            return ResolveOptional(configDir, config.DataDir);
        }
        if (!string.IsNullOrWhiteSpace(config.ServerWorkingDir))
        {
            return Path.Combine(ResolveOptional(configDir, config.ServerWorkingDir), "data");
        }
        string? exeDir = Path.GetDirectoryName(serverExe);
        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            string sourceDir = Path.GetFullPath(Path.Combine(exeDir, "..", "..", ".."));
            if (File.Exists(Path.Combine(sourceDir, "Eden.Server.csproj")))
            {
                return Path.Combine(sourceDir, "data");
            }
            return Path.Combine(exeDir, "data");
        }
        return Path.Combine(configDir, "data");
    }

    internal static string ResolveCredentialFile(string configDir, LauncherConfig config)
    {
        string name = string.IsNullOrWhiteSpace(config.CredentialFile) ? "LocalAdmin.xml" : config.CredentialFile;
        return Path.IsPathRooted(name) ? Path.GetFullPath(name) : Path.GetFullPath(Path.Combine(configDir, name));
    }

    internal static string GeneratePassword(int length = 24)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*()-_=+";
        byte[] bytes = RandomNumberGenerator.GetBytes(length);
        try
        {
            char[] chars = new char[length];
            for (int i = 0; i < length; i++)
            {
                chars[i] = alphabet[bytes[i] % alphabet.Length];
            }
            return new string(chars);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    internal static void SaveProtectedCredential(string credentialFile, string password)
    {
        byte[] plain = Encoding.Unicode.GetBytes(password);
        byte[] protectedBytes;
        try
        {
            protectedBytes = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
        string hex = Convert.ToHexString(protectedBytes);
        XDocument doc = new(
            new XElement("Objs",
                new XElement("SS", hex)
            )
        );
        string? parent = Path.GetDirectoryName(credentialFile);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }
        doc.Save(credentialFile);
    }

    internal static async Task ProvisionServerAdminAsync(string serverExe, string dataDir, string adminUser, string password)
    {
        Directory.CreateDirectory(dataDir);
        string worldPath = Path.Combine(dataDir, "world.sqlite");
        string args = $"--world \"{worldPath}\" --set-admin-password \"{adminUser}\" --admin-password-stdin";
        using Process proc = new()
        {
            StartInfo = new ProcessStartInfo(serverExe, args)
            {
                WorkingDirectory = Path.GetDirectoryName(serverExe) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };
        if (!proc.Start())
        {
            throw new InvalidOperationException("无法启动服务端凭据初始化命令。");
        }
        await proc.StandardInput.WriteLineAsync(password);
        await proc.StandardInput.WriteLineAsync(password);
        await proc.StandardInput.FlushAsync();
        proc.StandardInput.Close();
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        _ = await stdoutTask;
        string stderr = await stderrTask;
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"初始化管理员凭据失败（退出码 {proc.ExitCode}）：{stderr.Trim()}");
        }
    }
}

internal sealed class SetupDialog : Form
{
    private readonly string _configPath;
    private readonly string _configDir;
    private readonly LauncherConfig _initial;
    private readonly TextBox _clientBox = new() { Dock = DockStyle.Fill };
    private readonly TextBox _serverBox = new() { Dock = DockStyle.Fill };
    private readonly Label _hint = new() { AutoSize = true, ForeColor = Color.FromArgb(80, 90, 105) };
    private readonly Button _saveBtn = new() { Text = "保存并继续", Width = 130, Height = 34 };

    internal LauncherConfig ResultConfig { get; private set; }

    internal SetupDialog(string configPath, LauncherConfig initial, string serverExe)
    {
        _configPath = configPath;
        _configDir = Path.GetDirectoryName(configPath) ?? AppContext.BaseDirectory;
        _initial = initial;
        ResultConfig = initial;

        Text = "Eden 单机版 · 首次配置向导";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(640, 290);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Microsoft YaHei UI", 9.5f);

        _clientBox.Text = LauncherPaths.ResolveOptional(_configDir, initial.ClientRoot);
        _serverBox.Text = string.IsNullOrWhiteSpace(initial.ServerExe)
            ? (File.Exists(serverExe) ? serverExe : "")
            : LauncherPaths.ResolveOptional(_configDir, initial.ServerExe);

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 3,
            RowCount = 5,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        layout.Controls.Add(new Label { Text = "EVE 客户端目录：", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        layout.Controls.Add(_clientBox, 1, 0);
        Button browseClient = new() { Text = "浏览…", Width = 80 };
        browseClient.Click += (_, _) =>
        {
            using FolderBrowserDialog dlg = new() { Description = "选择自备 EVE Online Build 3662168 目录（包含 tq 与 ResFiles）" };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _clientBox.Text = dlg.SelectedPath;
            }
        };
        layout.Controls.Add(browseClient, 2, 0);

        layout.Controls.Add(new Label { Text = "服务端程序路径：", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        layout.Controls.Add(_serverBox, 1, 1);
        Button browseServer = new() { Text = "浏览…", Width = 80 };
        browseServer.Click += (_, _) =>
        {
            using OpenFileDialog dlg = new() { Filter = "Eden.Server.exe|Eden.Server.exe|所有程序|*.exe" };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _serverBox.Text = dlg.FileName;
            }
        };
        layout.Controls.Add(browseServer, 2, 1);

        _hint.Text = "请选择用 tools\\DevelopmentClient.ps1 准备好的 Build 3662168 独立副本。操作步骤见 README。\n首次保存会在本机生成加密的管理员凭据。";
        layout.Controls.Add(_hint, 0, 2);
        layout.SetColumnSpan(_hint, 3);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Padding = new Padding(0, 12, 0, 0) };
        Button cancelBtn = new() { Text = "取消", Width = 90, Height = 34 };
        cancelBtn.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        _saveBtn.Click += async (_, _) => await SaveAsync();
        buttons.Controls.Add(cancelBtn);
        buttons.Controls.Add(_saveBtn);
        layout.Controls.Add(buttons, 0, 3);
        layout.SetColumnSpan(buttons, 3);

        Controls.Add(layout);
    }

    private async Task SaveAsync()
    {
        string clientRoot = LauncherPaths.ResolveOptional(_configDir, _clientBox.Text.Trim());
        string serverExe = LauncherPaths.ResolveOptional(_configDir, _serverBox.Text.Trim());
        if (string.IsNullOrWhiteSpace(clientRoot)
            || !File.Exists(Path.Combine(clientRoot, "tq", "bin64", "exefile.exe"))
            || !File.Exists(Path.Combine(clientRoot, "tq", "resfileindex.txt"))
            || !Directory.Exists(Path.Combine(clientRoot, "ResFiles")))
        {
            MessageBox.Show(this, "所选客户端目录无效，请确认包含 tq\\bin64\\exefile.exe、tq\\resfileindex.txt 和 ResFiles 目录。", "配置检查", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!File.Exists(Path.Combine(clientRoot, ".eden-client-ready")))
        {
            MessageBox.Show(
                this,
                "这个目录尚未准备为独立副本。请按 README 运行 tools\\DevelopmentClient.ps1，再选择生成的副本目录。",
                "请选择已准备的客户端副本",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }
        if (string.IsNullOrWhiteSpace(serverExe) || !File.Exists(serverExe))
        {
            MessageBox.Show(this, "找不到指定的 Eden.Server.exe，请先选择正确的服务端程序路径。", "配置检查", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _saveBtn.Enabled = false;
        try
        {
            LauncherConfig updated = _initial with
            {
                ClientRoot = clientRoot,
                ServerExe = LauncherPaths.CompactPath(_configDir, serverExe),
            };

            string? configParent = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrWhiteSpace(configParent))
            {
                Directory.CreateDirectory(configParent);
            }
            string json = JsonSerializer.Serialize(updated, LauncherPaths.JsonOptions);
            File.WriteAllText(_configPath, json, Encoding.UTF8);

            string credPath = LauncherPaths.ResolveCredentialFile(_configDir, updated);
            if (!File.Exists(credPath))
            {
                string dataDir = LauncherPaths.ResolveDataDir(_configDir, serverExe, updated);
                string adminUser = string.IsNullOrWhiteSpace(updated.AdminUser) ? "LocalAdmin" : updated.AdminUser;
                string password = LauncherPaths.GeneratePassword();
                await LauncherPaths.ProvisionServerAdminAsync(serverExe, dataDir, adminUser, password);
                LauncherPaths.SaveProtectedCredential(credPath, password);
            }

            string bundledPortrait = Path.Combine(AppContext.BaseDirectory, "default-portrait.jpg");
            PortraitHelper.EnsureDefaultPortraitIfUnset(clientRoot, bundledPortrait, 90000001);

            ResultConfig = updated;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"保存配置失败：{ex.Message}", "配置错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _saveBtn.Enabled = true;
        }
    }
}

internal static class PortraitHelper
{
    private static string? GetEveCacheRoot(string clientRoot)
    {
        if (string.IsNullOrWhiteSpace(clientRoot))
        {
            return null;
        }
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            return null;
        }
        string tqPath = Path.GetFullPath(Path.Combine(clientRoot, "tq")).TrimEnd('\\', '/');
        string cacheKey = tqPath
            .ToLowerInvariant()
            .Replace(":", "", StringComparison.Ordinal)
            .Replace("\\", "_", StringComparison.Ordinal)
            .Replace("/", "_", StringComparison.Ordinal)
            .Replace(" ", "_", StringComparison.Ordinal)
            + "_127.0.0.1";
        return Path.Combine(localAppData, "CCP", "EVE", cacheKey, "cache");
    }

    internal static string? GetCharactersDir(string clientRoot) =>
        GetEveCacheRoot(clientRoot) is { } cache ? Path.Combine(cache, "Pictures", "Characters") : null;

    internal static void EnsureDefaultPortraitIfUnset(string clientRoot, string defaultPortraitPath, long pilotId)
    {
        try
        {
            if (!File.Exists(defaultPortraitPath))
            {
                return;
            }
            string? charsDir = GetCharactersDir(clientRoot);
            if (charsDir is null)
            {
                return;
            }
            string marker = Path.Combine(charsDir, ".eden-default-portrait-applied");
            string p512 = Path.Combine(charsDir, $"{pilotId}_512.jpg");
            if (File.Exists(marker) || File.Exists(p512))
            {
                return;
            }
            ApplyPortraitFile(clientRoot, pilotId, defaultPortraitPath);
            File.WriteAllText(marker, "applied", Encoding.UTF8);
        }
        catch (Exception)
        {
            // Ignore non-fatal portrait seeding issues.
        }
    }

    internal static void ApplyPortraitFile(string clientRoot, long pilotId, string sourceImagePath)
    {
        string charsDir = GetCharactersDir(clientRoot)
            ?? throw new InvalidOperationException("请先在「配置」中设置有效的 EVE 客户端目录。");
        Directory.CreateDirectory(charsDir);
        using Image src = Image.FromFile(sourceImagePath);
        SaveCroppedJpeg(src, 512, Path.Combine(charsDir, $"{pilotId}_512.jpg"));
        SaveCroppedJpeg(src, 256, Path.Combine(charsDir, $"{pilotId}_256.jpg"));
        ClearScenePortraits(clientRoot, pilotId);
        File.WriteAllText(Path.Combine(charsDir, ".eden-default-portrait-applied"), "applied", Encoding.UTF8);
    }

    internal static void RestoreDefault3D(string clientRoot, long pilotId)
    {
        string? charsDir = GetCharactersDir(clientRoot);
        if (charsDir is null)
        {
            return;
        }
        foreach (int size in new[] { 512, 256 })
        {
            string file = Path.Combine(charsDir, $"{pilotId}_{size}.jpg");
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
        ClearScenePortraits(clientRoot, pilotId);
        Directory.CreateDirectory(charsDir);
        File.WriteAllText(Path.Combine(charsDir, ".eden-default-portrait-applied"), "restored", Encoding.UTF8);
    }

    internal static Image? LoadPreviewImage(string clientRoot, long pilotId)
    {
        string? charsDir = GetCharactersDir(clientRoot);
        if (charsDir is null)
        {
            return null;
        }
        string path = Path.Combine(charsDir, $"{pilotId}_512.jpg");
        if (!File.Exists(path))
        {
            path = Path.Combine(charsDir, $"{pilotId}_256.jpg");
        }
        if (!File.Exists(path))
        {
            return null;
        }
        byte[] bytes = File.ReadAllBytes(path);
        MemoryStream stream = new(bytes);
        return Image.FromStream(stream);
    }

    private static void ClearScenePortraits(string clientRoot, long pilotId)
    {
        string? cacheRoot = GetEveCacheRoot(clientRoot);
        if (cacheRoot is null)
        {
            return;
        }
        string sceneDir = Path.Combine(cacheRoot, "Storage", "scene_portraits");
        if (!Directory.Exists(sceneDir))
        {
            return;
        }
        foreach (string file in Directory.EnumerateFiles(sceneDir, $"{pilotId}_*"))
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Ignore locked cache files.
            }
        }
    }

    private static void SaveCroppedJpeg(Image src, int size, string destination)
    {
        int side = Math.Min(src.Width, src.Height);
        int sx = src.Width > src.Height ? (src.Width - side) / 2 : 0;
        int sy = 0;
        using Bitmap bmp = new(size, size, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.Clear(Color.White);
            g.DrawImage(src, new Rectangle(0, 0, size, size), new Rectangle(sx, sy, side, side), GraphicsUnit.Pixel);
        }
        ImageCodecInfo codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using EncoderParameters encParams = new(1);
        encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
        bmp.Save(destination, codec, encParams);
    }
}

internal sealed class CharacterManagerDialog : Form
{
    private sealed record PilotEntry(long Id, long AccountId, string Name)
    {
        public override string ToString() => $"{Name}  (ID: {Id} / 账号: {AccountId})";
    }

    private readonly string _serverExe;
    private readonly string _worldPath;
    private readonly string _clientRoot;
    private readonly string _dotnetRoot;
    private readonly ComboBox _pilotBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox _nameBox = new() { Dock = DockStyle.Fill };
    private readonly PictureBox _preview = new()
    {
        Size = new Size(160, 160),
        SizeMode = PictureBoxSizeMode.Zoom,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Color.FromArgb(240, 242, 245),
    };
    private readonly Label _portraitState = new() { AutoSize = true, ForeColor = Color.FromArgb(75, 85, 99) };
    private readonly Label _statusLabel = new() { AutoSize = true, ForeColor = Color.FromArgb(30, 64, 175) };

    internal CharacterManagerDialog(string serverExe, string dataDir, string clientRoot, string dotnetRoot = "")
    {
        _serverExe = serverExe;
        _worldPath = Path.Combine(dataDir, "world.sqlite");
        _clientRoot = clientRoot;
        _dotnetRoot = dotnetRoot;

        Text = "角色管理（修改角色名 / 自定义头像）";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(560, 420);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Microsoft YaHei UI", 9.5f);

        TableLayoutPanel root = new()
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 4,
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        TableLayoutPanel selectRow = new() { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
        selectRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        selectRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        selectRow.Controls.Add(new Label { Text = "选择角色：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 0);
        selectRow.Controls.Add(_pilotBox, 1, 0);
        root.Controls.Add(selectRow, 0, 0);

        GroupBox renameGroup = new() { Text = "修改角色名称（角色 ID）", Dock = DockStyle.Fill, Padding = new Padding(10), Height = 90 };
        TableLayoutPanel renameRow = new() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        renameRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        renameRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        renameRow.Controls.Add(_nameBox, 0, 0);
        Button saveNameBtn = new() { Text = "保存新名字", Width = 110, Height = 29, Margin = new Padding(8, 0, 0, 0) };
        saveNameBtn.Click += async (_, _) => await RenameSelectedAsync();
        renameRow.Controls.Add(saveNameBtn, 1, 0);
        Label nameTip = new()
        {
            Text = "提示：修改角色名需先「安全停服」；建议使用 3~37 位英文/数字/空格/-/' 以获得最佳兼容性。",
            AutoSize = true,
            ForeColor = Color.FromArgb(100, 110, 125),
            Margin = new Padding(0, 6, 0, 0),
        };
        renameRow.Controls.Add(nameTip, 0, 1);
        renameRow.SetColumnSpan(nameTip, 2);
        renameGroup.Controls.Add(renameRow);
        root.Controls.Add(renameGroup, 0, 1);

        GroupBox portraitGroup = new() { Text = "角色头像设置（自动裁剪 512×512 / 256×256）", Dock = DockStyle.Fill, Padding = new Padding(10) };
        TableLayoutPanel pGrid = new() { Dock = DockStyle.Fill, ColumnCount = 2 };
        pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        pGrid.Controls.Add(_preview, 0, 0);

        FlowLayoutPanel pButtons = new()
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 4, 0, 0),
        };
        Button pickImgBtn = new() { Text = "选择本地图片并裁剪…", Width = 220, Height = 34, Margin = new Padding(0, 0, 0, 8) };
        pickImgBtn.Click += (_, _) => PickPortrait();
        Button defaultImgBtn = new() { Text = "使用默认头像（Cantabile）", Width = 220, Height = 34, Margin = new Padding(0, 0, 0, 8) };
        defaultImgBtn.Click += (_, _) => ApplyDefaultPortrait();
        Button restore3DBtn = new() { Text = "恢复原版 3D 头像", Width = 220, Height = 34, Margin = new Padding(0, 0, 0, 10) };
        restore3DBtn.Click += (_, _) => RestoreOriginalPortrait();
        pButtons.Controls.Add(pickImgBtn);
        pButtons.Controls.Add(defaultImgBtn);
        pButtons.Controls.Add(restore3DBtn);
        pButtons.Controls.Add(_portraitState);
        pGrid.Controls.Add(pButtons, 1, 0);
        portraitGroup.Controls.Add(pGrid);
        root.Controls.Add(portraitGroup, 0, 2);

        FlowLayoutPanel footer = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        Button closeBtn = new() { Text = "关闭", Width = 90, Height = 32 };
        closeBtn.Click += (_, _) => Close();
        footer.Controls.Add(closeBtn);
        footer.Controls.Add(_statusLabel);
        root.Controls.Add(footer, 0, 3);

        Controls.Add(root);

        _pilotBox.SelectedIndexChanged += (_, _) => OnSelectionChanged();
        Shown += async (_, _) => await LoadPilotsAsync();
    }

    private PilotEntry? SelectedPilot => _pilotBox.SelectedItem as PilotEntry;

    private async Task LoadPilotsAsync(long? selectId = null)
    {
        _pilotBox.Items.Clear();
        if (!File.Exists(_serverExe) || !File.Exists(_worldPath))
        {
            _statusLabel.Text = "未找到存档 world.sqlite，请先完成开服初始化。";
            return;
        }
        try
        {
            (int exit, string stdout, string stderr) = await RunOutputAsync(_serverExe, $"--world \"{_worldPath}\" --list-pilots", _dotnetRoot);
            if (exit != 0)
            {
                _statusLabel.Text = $"读取角色失败：{stderr.Trim()}";
                return;
            }
            using JsonDocument doc = JsonDocument.Parse(stdout);
            foreach (JsonElement el in doc.RootElement.EnumerateArray())
            {
                long id = el.GetProperty("id").GetInt64();
                long accountId = el.GetProperty("accountId").GetInt64();
                string name = el.GetProperty("name").GetString() ?? "";
                _pilotBox.Items.Add(new PilotEntry(id, accountId, name));
            }
            if (_pilotBox.Items.Count > 0)
            {
                int idx = 0;
                if (selectId is long target)
                {
                    for (int i = 0; i < _pilotBox.Items.Count; i++)
                    {
                        if (_pilotBox.Items[i] is PilotEntry entry && entry.Id == target)
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                _pilotBox.SelectedIndex = idx;
                _statusLabel.Text = $"已加载 {_pilotBox.Items.Count} 个角色";
            }
            else
            {
                _statusLabel.Text = "当前存档暂无角色。";
            }
        }
        catch (Exception ex)
        {
            _statusLabel.Text = $"读取失败：{ex.Message}";
        }
    }

    private void OnSelectionChanged()
    {
        if (SelectedPilot is { } pilot)
        {
            _nameBox.Text = pilot.Name;
            RefreshPreview(pilot.Id);
        }
        else
        {
            _nameBox.Text = "";
            SetPreview(null);
        }
    }

    private void RefreshPreview(long pilotId)
    {
        try
        {
            Image? img = PortraitHelper.LoadPreviewImage(_clientRoot, pilotId);
            SetPreview(img);
            _portraitState.Text = img is not null ? "当前：自定义本地头像（重启游戏生效）" : "当前：游戏默认 3D 渲染头像";
        }
        catch (Exception)
        {
            SetPreview(null);
            _portraitState.Text = "当前：预览读取失败";
        }
    }

    private void SetPreview(Image? next)
    {
        Image? old = _preview.Image;
        _preview.Image = next;
        old?.Dispose();
    }

    private async Task RenameSelectedAsync()
    {
        if (SelectedPilot is not { } pilot)
        {
            return;
        }
        if (Process.GetProcessesByName("Eden.Server").Length > 0 || Process.GetProcessesByName("exefile").Length > 0)
        {
            MessageBox.Show(this, "请先退出游戏并点击顶部「安全停服」，再修改角色名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        string nextName = _nameBox.Text.Trim();
        if (nextName.Length is < 2 or > 37)
        {
            MessageBox.Show(this, "角色名称长度需在 2 到 37 个字符之间。", "格式检查", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            (int exit, string stdout, string stderr) = await RunOutputAsync(_serverExe, $"--world \"{_worldPath}\" --rename-pilot {pilot.Id} \"{nextName}\"", _dotnetRoot);
            if (exit != 0)
            {
                MessageBox.Show(this, $"修改失败：{(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim()}", "修改失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            _statusLabel.Text = $"已将角色改名为：{nextName}";
            await LoadPilotsAsync(pilot.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"修改失败：{ex.Message}", "修改失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void PickPortrait()
    {
        if (SelectedPilot is not { } pilot)
        {
            return;
        }
        using OpenFileDialog dlg = new()
        {
            Title = "选择角色头像图片",
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.webp|所有文件|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        try
        {
            PortraitHelper.ApplyPortraitFile(_clientRoot, pilot.Id, dlg.FileName);
            RefreshPreview(pilot.Id);
            _statusLabel.Text = "自定义头像已裁剪保存（重启客户端生效）";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"裁剪保存失败：{ex.Message}", "头像错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyDefaultPortrait()
    {
        if (SelectedPilot is not { } pilot)
        {
            return;
        }
        string defaultFile = Path.Combine(AppContext.BaseDirectory, "default-portrait.jpg");
        if (!File.Exists(defaultFile))
        {
            MessageBox.Show(this, "未找到默认头像文件 default-portrait.jpg。", "头像提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            PortraitHelper.ApplyPortraitFile(_clientRoot, pilot.Id, defaultFile);
            RefreshPreview(pilot.Id);
            _statusLabel.Text = "已应用默认头像（Cantabile）";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"应用失败：{ex.Message}", "头像错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RestoreOriginalPortrait()
    {
        if (SelectedPilot is not { } pilot)
        {
            return;
        }
        try
        {
            PortraitHelper.RestoreDefault3D(_clientRoot, pilot.Id);
            RefreshPreview(pilot.Id);
            _statusLabel.Text = "已恢复游戏原版 3D 头像";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"恢复失败：{ex.Message}", "头像错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SetPreview(null);
        }
        base.Dispose(disposing);
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunOutputAsync(string fileName, string arguments, string dotnetRoot = "")
    {
        ProcessStartInfo psi = new(fileName, arguments)
        {
            WorkingDirectory = Path.GetDirectoryName(fileName) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
        {
            psi.Environment["DOTNET_ROOT"] = dotnetRoot;
        }
        using Process proc = new() { StartInfo = psi };
        if (!proc.Start())
        {
            return (1, "", "无法启动服务端进程。");
        }
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return (proc.ExitCode, await stdoutTask, await stderrTask);
    }
}

internal sealed class PanelWindow : Form
{
    private readonly string _configPath;
    private readonly string _configDir;
    private LauncherConfig _config;
    private readonly WebView2 _browser = new() { Dock = DockStyle.Fill };
    private readonly Label _status = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        Text = "正在检查本机 Eden 服务…",
        Font = new Font("Microsoft YaHei UI", 13),
    };
    private readonly FlowLayoutPanel _bar = new()
    {
        Dock = DockStyle.Top,
        Height = 60,
        Padding = new Padding(10, 7, 0, 0),
        BackColor = Color.FromArgb(19, 31, 46),
        WrapContents = false,
    };
    private readonly Label _state = new()
    {
        AutoSize = false,
        Width = 205,
        Height = 40,
        ForeColor = Color.White,
        TextAlign = ContentAlignment.MiddleCenter,
    };
    private readonly bool _test;
    private bool _busy;
    private bool _attempted;

    private string Host => $"http://127.0.0.1:{(_config.AdminPort is > 0 and <= 65535 ? _config.AdminPort : 26003)}";
    private string ServerExe => LauncherPaths.ResolveServerExe(_configDir, _config);
    private string ControlExe => LauncherPaths.ResolveControlExe(_configDir);
    private string CredentialFile => LauncherPaths.ResolveCredentialFile(_configDir, _config);
    private string AdminUser => string.IsNullOrWhiteSpace(_config.AdminUser) ? "LocalAdmin" : _config.AdminUser;

    internal PanelWindow(bool check)
    {
        _test = check;
        (_configPath, _config, bool exists) = LauncherPaths.Load();
        _configDir = Path.GetDirectoryName(_configPath) ?? AppContext.BaseDirectory;

        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1220, 820);
        MinimumSize = new Size(860, 560);
        Font = new Font("Microsoft YaHei UI", 10);
        Text = "Eden  ·  单机控制台";
        if (_test)
        {
            Opacity = 0;
            ShowInTaskbar = false;
        }

        Controls.Add(_status);
        Controls.Add(_bar);
        _bar.Controls.Add(_state);
        AddButton("开服", "start", Color.Teal);
        AddButton("启动游戏", "play", Color.FromArgb(25, 101, 173));
        AddButton("安全停服", "stop", Color.FromArgb(141, 55, 64));
        AddButton("刷新后台", "refresh", Color.SlateGray);
        AddButton("角色管理", "characters", Color.FromArgb(90, 72, 130));
        AddButton("配置", "setup", Color.FromArgb(72, 85, 99));
        _bar.Enabled = false;

        Shown += async (_, _) => await InitializeAsync(exists);
    }

    private void AddButton(string text, string cmd, Color color)
    {
        Button button = new()
        {
            Text = text,
            BackColor = color,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Width = 102,
            Height = 38,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += async (_, _) =>
        {
            if (cmd == "setup")
            {
                OpenSetupDialog();
                return;
            }
            if (cmd == "characters")
            {
                OpenCharacterManager();
                return;
            }
            await ActionAsync(cmd);
        };
        _bar.Controls.Add(button);
    }

    private void OpenCharacterManager()
    {
        string serverExe = ServerExe;
        string dataDir = LauncherPaths.ResolveDataDir(_configDir, serverExe, _config);
        string clientRoot = LauncherPaths.ResolveOptional(_configDir, _config.ClientRoot);
        string dotnetRoot = LauncherPaths.ResolveOptional(_configDir, _config.DotnetRoot);
        using CharacterManagerDialog dlg = new(serverExe, dataDir, clientRoot, dotnetRoot);
        _ = dlg.ShowDialog(this);
    }

    private bool OpenSetupDialog()
    {
        using SetupDialog dlg = new(_configPath, _config, ServerExe);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _config = dlg.ResultConfig;
            return true;
        }
        return false;
    }

    private async Task InitializeAsync(bool configExists)
    {
        try
        {
            if (!_test && (!configExists || string.IsNullOrWhiteSpace(_config.ClientRoot) || !File.Exists(CredentialFile)))
            {
                if (!OpenSetupDialog() && !File.Exists(CredentialFile))
                {
                    Fail("尚未完成首次配置，请点击「配置」指定客户端目录并初始化凭据。");
                    return;
                }
            }

            string profileDir = Path.Combine(AppContext.BaseDirectory, "Profile");
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, profileDir);
            Controls.Add(_browser);
            _browser.BringToFront();
            _bar.SendToBack();
            await _browser.EnsureCoreWebView2Async(env);

            CoreWebView2 core = _browser.CoreWebView2;
            string zhPath = Path.Combine(AppContext.BaseDirectory, "zh.js");
            if (File.Exists(zhPath))
            {
                // Keep the translation script restricted to the exact configured loopback origin.
                string script = File.ReadAllText(zhPath, Encoding.UTF8)
                    .Replace("http://127.0.0.1:26003", Host, StringComparison.Ordinal);
                await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            }
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.NavigationStarting += (_, e) =>
            {
                if (!IsLocal(e.Uri))
                {
                    e.Cancel = true;
                }
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (IsLocal(e.Uri))
                {
                    core.Navigate(e.Uri);
                }
            };
            core.NavigationCompleted += async (_, e) => await OnNavigationCompletedAsync(core, e);
            _browser.Visible = false;
            await ActionAsync(_test ? "start" : "refresh");
        }
        catch (Exception ex)
        {
            Fail($"初始化失败：{ex.GetType().Name} - {ex.Message}");
        }
    }

    private async Task OnNavigationCompletedAsync(CoreWebView2 core, CoreWebView2NavigationCompletedEventArgs e)
    {
        try
        {
            if (!e.IsSuccess || !IsLocal(core.Source))
            {
                _state.Text = "连接已断开，请刷新";
                return;
            }
            Uri uri = new(core.Source);
            if (uri.AbsolutePath == "/login")
            {
                if (_attempted || uri.Query.Contains("failed", StringComparison.OrdinalIgnoreCase))
                {
                    Fail("自动登录未成功，请核对本地管理员凭据。");
                    return;
                }
                _attempted = true;
                if (!await TrustedAsync())
                {
                    Fail("监听进程已改变，未发送凭据。");
                    return;
                }
                if (!File.Exists(CredentialFile))
                {
                    Fail("找不到本地凭据文件 LocalAdmin.xml，请先点击「配置」初始化。");
                    return;
                }
                XDocument doc = XDocument.Load(CredentialFile);
                string hex = doc.Descendants().Single(x => x.Name.LocalName == "SS").Value;
                byte[] encrypted = Convert.FromHexString(hex);
                byte[] plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                string passwordJson;
                try
                {
                    passwordJson = JsonSerializer.Serialize(Encoding.Unicode.GetString(plain));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
                string userJson = JsonSerializer.Serialize(AdminUser);
                string hostJson = JsonSerializer.Serialize(Host);
                string script =
                    $"(()=>{{if(location.origin!=={hostJson}||location.pathname!='/login')return false;" +
                    $"const f=document.querySelector('form[action=\"/session/login\"]');" +
                    $"if(!f||f.method!=='post'||f.action!==location.origin+'/session/login')return false;" +
                    $"f.elements.namedItem('name').value={userJson};" +
                    $"f.elements.namedItem('password').value={passwordJson};" +
                    $"f.requestSubmit();return true}})()";
                string result = await core.ExecuteScriptAsync(script);
                if (result == "false")
                {
                    Fail("登录表单发生变化，已停止自动填写。");
                }
                return;
            }

            if (_test)
            {
                // A fresh installation redirects to setup. An existing world opens Settings.
                string ok = await core.ExecuteScriptAsync("""
                    (() => {
                        const admin = document.querySelector('.admin-nav form[action="/logout"]');
                        if (!admin || document.querySelector('input[type=password]') ||
                            document.documentElement.lang !== 'zh-CN' ||
                            document.querySelector('.admin-brand small')?.textContent.trim() !== '服务器管理') {
                            return false;
                        }
                        if (location.pathname === '/world/setup') {
                            return !!document.querySelector('main form[action="/api/admin/world/setup"]') &&
                                document.querySelector('main h1')?.textContent.trim() === '创建你的世界';
                        }
                        return location.pathname === '/' && !!document.querySelector('main .settings-hero') &&
                            document.querySelector('main h1')?.textContent.trim() === '世界设置';
                    })()
                    """);
                if (ok != "true")
                {
                    Fail("管理页验证失败。");
                    return;
                }
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "test.txt"), $"OK {uri.AbsolutePath} login={_attempted}");
                Close();
                return;
            }

            _attempted = false;
            _status.Visible = false;
            _browser.BringToFront();
            _bar.SendToBack();
        }
        catch (Exception ex)
        {
            Fail($"管理页登录失败：{ex.GetType().Name}");
        }
    }

    private async Task ActionAsync(string cmd)
    {
        if (_busy)
        {
            return;
        }
        if (cmd == "stop")
        {
            if (Process.GetProcessesByName("exefile").Length > 0)
            {
                MessageBox.Show(this, "请先退出游戏。");
                return;
            }
            if (MessageBox.Show(this, "未保存的设置将丢失，确认保存世界并停服？", "安全停服", MessageBoxButtons.YesNo) != DialogResult.Yes)
            {
                return;
            }
        }

        _busy = true;
        _bar.Enabled = false;
        try
        {
            _state.Text = cmd switch
            {
                "stop" => "正在保存并停服…",
                "play" => "正在启动游戏…",
                "start" => "正在启动服务端…",
                _ => "正在检查管理后台…",
            };
            if (!_browser.Visible)
            {
                _status.Text = _state.Text;
            }
            bool commandSucceeded = false;
            if (cmd != "refresh")
            {
                string controlExe = ControlExe;
                if (!File.Exists(controlExe))
                {
                    MessageBox.Show(this, $"找不到控制程序：{controlExe}");
                }
                else
                {
                    int exitCode = await RunAsync(controlExe, cmd + " quiet");
                    commandSucceeded = exitCode == 0;
                    if (exitCode != 0)
                    {
                        MessageBox.Show(this, "操作未成功，请查看程序目录内的 control.log。");
                    }
                }
            }

            bool started = commandSucceeded && cmd is ("start" or "play");
            if (started)
            {
                _state.Text = "正在连接管理后台…";
                _status.Text = _state.Text;
            }
            bool trusted = await TrustedAsync();
            // The game port can be ready before the administration listener.
            for (int retry = 0; started && !trusted && retry < 3; retry++)
            {
                await Task.Delay(1000);
                trusted = await TrustedAsync();
            }
            if (trusted)
            {
                _state.Text = "●  服务运行中";
                if (cmd == "refresh" || !_browser.Visible || _browser.Source is null)
                {
                    _attempted = false;
                    _browser.Visible = true;
                    _browser.CoreWebView2.Navigate(Host + "/");
                }
            }
            else
            {
                _browser.Visible = false;
                _status.Visible = true;
                _status.Text = started
                    ? "启动已完成，但管理后台尚未连接。请稍后点击「刷新后台」。"
                    : "未连接到管理后台。已开服请点击「刷新后台」，否则请点击「开服」或「启动游戏」。";
                _state.Text = commandSucceeded && cmd == "stop" ? "○  已停服" : "○  后台未连接";
            }
        }
        catch (Exception ex)
        {
            _state.Text = "操作失败";
            _status.Text = "操作失败，请检查 control.log 或点击「刷新后台」。";
            MessageBox.Show(this, ex.Message);
        }
        finally
        {
            _busy = false;
            _bar.Enabled = true;
        }
    }

    private bool IsLocal(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out Uri? uri)
        && string.Equals(uri.GetLeftPart(UriPartial.Authority), Host, StringComparison.OrdinalIgnoreCase);

    private static async Task<int> RunAsync(string path, string arguments)
    {
        // EdenControl logs to control.log. Descendants can keep redirected pipes open for the entire game session.
        using Process? proc = Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = false, CreateNoWindow = true });
        if (proc is null)
        {
            return 1;
        }
        await proc.WaitForExitAsync();
        return proc.ExitCode;
    }

    private async Task<bool> TrustedAsync()
    {
        string expectedExe = ServerExe;
        if (!File.Exists(expectedExe))
        {
            return false;
        }
        int port = _config.AdminPort is > 0 and <= 65535 ? _config.AdminPort : 26003;
        string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        string escaped = expectedExe.Replace("'", "''", StringComparison.Ordinal);
        string cmd =
            $"-NoProfile -NonInteractive -Command \"$c=Get-NetTCPConnection -State Listen -LocalAddress 127.0.0.1 -LocalPort {port} -ErrorAction Stop; " +
            $"if((Get-Process -Id $c.OwningProcess).Path -eq '{escaped}'){{exit 0}};exit 1\"";
        return await RunAsync(ps, cmd) == 0;
    }

    private void Fail(string text)
    {
        Environment.ExitCode = 1;
        if (!_test)
        {
            MessageBox.Show(this, text, "Eden GM");
        }
        else
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "test.txt"), text);
        }
        Close();
    }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new PanelWindow(args.Contains("test", StringComparer.OrdinalIgnoreCase)));
    }
}
