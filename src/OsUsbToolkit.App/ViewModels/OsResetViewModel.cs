using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using OsUsbToolkit.App.Infrastructure;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;

namespace OsUsbToolkit.App.ViewModels;

public class OsResetViewModel : ObservableObject
{
    private readonly OsResetService _resetService = new();
    private readonly BoundedLogBuffer _logBuffer = new(200);

    public Action? OnOpenBackupTab { get; set; }

    public ObservableCollection<string> AvailableTimeZones { get; } = new()
    {
        "SE Asia Standard Time",
        "Singapore Standard Time",
        "Tokyo Standard Time",
        "UTC",
        "Pacific Standard Time",
        "Eastern Standard Time"
    };

    public ObservableCollection<string> AvailableLocales { get; } = new()
    {
        "en-US",
        "vi-VN"
    };

    private OsResetMode _selectedMode = OsResetMode.RemoveEverything;
    public OsResetMode SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (SetProperty(ref _selectedMode, value))
            {
                OnPropertyChanged(nameof(IsRemoveEverything));
                OnPropertyChanged(nameof(IsRemoveEverythingCleanDrive));
                OnPropertyChanged(nameof(IsKeepMyFiles));
                OnPropertyChanged(nameof(CanConfigureLocalAccount));
                OnPropertyChanged(nameof(SelectedModeSummary));
            }
        }
    }

    public bool IsRemoveEverything
    {
        get => SelectedMode == OsResetMode.RemoveEverything;
        set { if (value) SelectedMode = OsResetMode.RemoveEverything; }
    }

    public bool IsRemoveEverythingCleanDrive
    {
        get => SelectedMode == OsResetMode.RemoveEverythingCleanDrive;
        set { if (value) SelectedMode = OsResetMode.RemoveEverythingCleanDrive; }
    }

    public bool IsKeepMyFiles
    {
        get => SelectedMode == OsResetMode.KeepMyFiles;
        set { if (value) SelectedMode = OsResetMode.KeepMyFiles; }
    }

    public string SelectedModeSummary => OsResetService.GetModeDisplayName(SelectedMode);

    private bool _automateOobe = true;
    public bool AutomateOobe
    {
        get => _automateOobe;
        set
        {
            if (SetProperty(ref _automateOobe, value))
            {
                OnPropertyChanged(nameof(CanConfigureLocalAccount));
            }
        }
    }

    public bool CanConfigureLocalAccount => AutomateOobe && SelectedMode != OsResetMode.KeepMyFiles;

    private string _localAccountName = "Admin";
    public string LocalAccountName
    {
        get => _localAccountName;
        set => SetProperty(ref _localAccountName, value);
    }

    private string _localAccountPassword = string.Empty;
    public string LocalAccountPassword
    {
        get => _localAccountPassword;
        set => SetProperty(ref _localAccountPassword, value);
    }

    private string _computerName = string.Empty;
    public string ComputerName
    {
        get => _computerName;
        set => SetProperty(ref _computerName, value);
    }

    private string _selectedTimeZone = "SE Asia Standard Time";
    public string SelectedTimeZone
    {
        get => _selectedTimeZone;
        set => SetProperty(ref _selectedTimeZone, value);
    }

    private string _selectedLocale = "en-US";
    public string SelectedLocale
    {
        get => _selectedLocale;
        set => SetProperty(ref _selectedLocale, value);
    }

    private bool _bypassMicrosoftAccount = true;
    public bool BypassMicrosoftAccount
    {
        get => _bypassMicrosoftAccount;
        set => SetProperty(ref _bypassMicrosoftAccount, value);
    }

    private bool _autoLaunchPostInstallToolkit = true;
    public bool AutoLaunchPostInstallToolkit
    {
        get => _autoLaunchPostInstallToolkit;
        set => SetProperty(ref _autoLaunchPostInstallToolkit, value);
    }

    private bool _cleanUpOemFilesAfterSetup = true;
    public bool CleanUpOemFilesAfterSetup
    {
        get => _cleanUpOemFilesAfterSetup;
        set => SetProperty(ref _cleanUpOemFilesAfterSetup, value);
    }

    private bool _isResetConfirmed;
    public bool IsResetConfirmed
    {
        get => _isResetConfirmed;
        set
        {
            if (SetProperty(ref _isResetConfirmed, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    private OsResetPreflightReport? _preflight;
    public OsResetPreflightReport? Preflight
    {
        get => _preflight;
        private set
        {
            if (SetProperty(ref _preflight, value))
            {
                OnPropertyChanged(nameof(WindowsVersionText));
                OnPropertyChanged(nameof(WinReStatusText));
                OnPropertyChanged(nameof(MdmWipeStatusText));
                OnPropertyChanged(nameof(DiskAndPowerText));
                OnPropertyChanged(nameof(ReadinessBadgeText));
                OnPropertyChanged(nameof(CanRunAutomatedReset));
                OnPropertyChanged(nameof(NeedsWinReEnable));
                OnPropertyChanged(nameof(AlertsSummaryText));
                OnPropertyChanged(nameof(HasAlerts));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public string WindowsVersionText => Preflight?.WindowsVersionText ?? "Đang kiểm tra...";
    public string WinReStatusText => Preflight?.WinReStatusText ?? "Đang kiểm tra...";
    public string MdmWipeStatusText => Preflight?.MdmWipeStatusText ?? "Đang kiểm tra...";
    public string DiskAndPowerText => Preflight == null
        ? "Đang kiểm tra..."
        : $"C:\\ trống {Preflight.SystemDriveFreeGb:F1} GB • {Preflight.PowerStatusText}";

    public bool CanRunAutomatedReset => Preflight?.CanRunAutomatedReset == true;
    public bool NeedsWinReEnable => Preflight != null && Preflight.IsAdministrator && !Preflight.IsWinReEnabled;

    public string ReadinessBadgeText => Preflight == null
        ? "Đang kiểm tra điều kiện hệ thống..."
        : Preflight.CanRunAutomatedReset
            ? "Sẵn sàng thiết lập lại tự động hoàn toàn (Zero-Touch)"
            : "Chưa đủ điều kiện chạy tự động — Xem chi tiết bên dưới";

    public bool HasAlerts => Preflight != null && (Preflight.Blockers.Count > 0 || Preflight.Warnings.Count > 0);

    public string AlertsSummaryText
    {
        get
        {
            if (Preflight == null) return string.Empty;
            var lines = new List<string>();
            foreach (var b in Preflight.Blockers) lines.Add($"[Chặn] {b}");
            foreach (var w in Preflight.Warnings) lines.Add($"[Lưu ý] {w}");
            return string.Join(Environment.NewLine, lines);
        }
    }

    private string _statusMessage = "Đang kiểm tra trạng thái WinRE và cơ chế thiết lập lại tự động của Windows...";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public string LogOutput => _logBuffer.Text;

    public ICommand RunPreflightCommand { get; }
    public ICommand EnableWinReCommand { get; }
    public ICommand OpenBackupTabCommand { get; }
    public ICommand StageOnlyCommand { get; }
    public ICommand CleanupStagedCommand { get; }
    public ICommand StartAutomatedResetCommand { get; }
    public ICommand LaunchManualWizardCommand { get; }

    public OsResetViewModel()
    {
        RunPreflightCommand = new AsyncRelayCommand(RunPreflightAsync, () => !IsBusy);
        EnableWinReCommand = new AsyncRelayCommand(EnableWinReAsync, () => !IsBusy && NeedsWinReEnable);
        OpenBackupTabCommand = new RelayCommand(_ => OnOpenBackupTab?.Invoke());
        StageOnlyCommand = new AsyncRelayCommand(StageOnlyAsync, () => !IsBusy && Preflight?.IsAdministrator == true);
        CleanupStagedCommand = new AsyncRelayCommand(CleanupStagedAsync, () => !IsBusy && Preflight?.IsAdministrator == true);
        StartAutomatedResetCommand = new AsyncRelayCommand(StartAutomatedResetAsync, () => !IsBusy && IsResetConfirmed && CanRunAutomatedReset);
        LaunchManualWizardCommand = new RelayCommand(_ => LaunchManualWizard(), _ => !IsBusy);

        _ = RunPreflightAsync();
    }

    private OsResetOptions BuildOptions() => new()
    {
        Mode = SelectedMode,
        AutomateOobe = AutomateOobe,
        LocalAccountName = LocalAccountName,
        LocalAccountPassword = LocalAccountPassword,
        ComputerName = ComputerName,
        TimeZone = SelectedTimeZone,
        UiLocale = SelectedLocale,
        BypassMicrosoftAccount = BypassMicrosoftAccount,
        AutoLaunchPostInstallToolkit = AutoLaunchPostInstallToolkit,
        CleanUpOemFilesAfterSetup = CleanUpOemFilesAfterSetup
    };

    private async Task RunPreflightAsync()
    {
        IsBusy = true;
        try
        {
            StatusMessage = "Đang kiểm tra điều kiện thiết lập lại HĐH tự động (Admin, WinRE, MDM_RemoteWipe, dung lượng ổ C)...";
            var report = await _resetService.RunPreflightCheckAsync();
            Preflight = report;

            AppendLog($"Kiểm tra hoàn tất: {report.WindowsVersionText} | WinRE: {report.WinReStatusText} | MDM: {report.MdmWipeStatusText} | C:\\ trống: {report.SystemDriveFreeGb:F1} GB");
            if (report.HasStagedOemAutomation)
            {
                AppendLog("Phát hiện đã có kịch bản tự động OOBE được chuẩn bị sẵn trong C:\\Recovery\\OEM.");
            }
            StatusMessage = report.CanRunAutomatedReset
                ? "Hệ thống đã sẵn sàng cho quá trình thiết lập lại HĐH tự động hoàn toàn."
                : "Hệ thống có một số điều kiện cần xử lý trước khi chạy tự động.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi kiểm tra hệ thống: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task EnableWinReAsync()
    {
        IsBusy = true;
        try
        {
            StatusMessage = "Đang bật Windows Recovery Environment (reagentc /enable)...";
            AppendLog("Chạy lệnh: reagentc /enable");
            var (success, output) = await _resetService.EnableWinReAsync();
            AppendLog(output);
            StatusMessage = success ? "Đã bật WinRE thành công." : "Không thể bật WinRE tự động.";
        }
        finally
        {
            IsBusy = false;
        }

        await RunPreflightAsync();
    }

    private async Task StageOnlyAsync()
    {
        IsBusy = true;
        try
        {
            var options = BuildOptions();
            StatusMessage = "Đang tạo kịch bản tự động OOBE tại C:\\Recovery\\OEM (chưa khởi động lại)...";
            var result = await Task.Run(() => _resetService.StagePostResetAutomation(options));
            AppendLog($"Đã chuẩn bị kịch bản tự động tại: {result.OemDirectory}");
            AppendLog($"  • {result.ResetConfigPath}");
            AppendLog($"  • {result.ApplyScriptPath}");
            AppendLog($"  • {result.UnattendPath}");
            AppendLog($"  • {result.SetupCompletePath}");
            StatusMessage = "Đã tạo xong kịch bản tự động OOBE (chế độ chuẩn bị — máy chưa Reset).";
            MessageBox.Show(
                $"Đã tạo thành công bộ kịch bản tự động OOBE tại:\n{result.OemDirectory}\n\nMáy chưa bị Reset. Bạn có thể kiểm tra tệp hoặc bấm 'Bắt đầu Thiết lập lại HĐH tự động' khi sẵn sàng.",
                "Chuẩn bị kịch bản thành công",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi tạo kịch bản: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi tạo kịch bản tự động", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }

        await RunPreflightAsync();
    }

    private async Task CleanupStagedAsync()
    {
        IsBusy = true;
        try
        {
            var removed = await Task.Run(() => _resetService.CleanupStagedAutomation());
            var msg = removed
                ? "Đã dọn sạch kịch bản tự động cũ trong C:\\Recovery\\OEM (và khôi phục ResetConfig.xml gốc nếu có)."
                : "Không tìm thấy kịch bản tự động nào của OS USB Toolkit trong C:\\Recovery\\OEM.";
            AppendLog(msg);
            StatusMessage = msg;
        }
        catch (Exception ex)
        {
            AppendLog($"[LỖI] {ex.Message}");
            StatusMessage = $"Lỗi dọn dẹp: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }

        await RunPreflightAsync();
    }

    private async Task StartAutomatedResetAsync()
    {
        var options = BuildOptions();
        var accountSummary = options.AutomateOobe
            ? (options.Mode == OsResetMode.KeepMyFiles
                ? "Tự động bỏ qua màn hình OOBE sau khi Reset."
                : $"Tự động bỏ qua OOBE, tạo tài khoản cục bộ '{OsResetService.SanitizeAccountName(options.LocalAccountName)}' và đăng nhập thẳng vào Desktop.")
            : "Hiển thị màn hình thiết lập OOBE mặc định của Windows sau khi Reset.";

        var warningBody =
            $"CẢNH BÁO QUAN TRỌNG — THIẾT LẬP LẠI HỆ ĐIỀU HÀNH TỰ ĐỘNG\n\n" +
            $"• Chế độ: {OsResetService.GetModeDisplayName(options.Mode)}\n" +
            $"• Sau khi Reset: {accountSummary}\n" +
            $"• Máy tính sẽ TỰ ĐỘNG KHỞI ĐỘNG LẠI NGAY LẬP TỨC vào WinRE và tiến hành thiết lập lại mà không cần thao tác thêm.\n\n" +
            $"Mọi ứng dụng đã cài (và dữ liệu cá nhân nếu chọn Xóa toàn bộ) sẽ bị xóa vĩnh viễn!\n\n" +
            $"Bạn có chắc chắn muốn thực hiện ngay bây giờ không?";

        var confirm = MessageBox.Show(
            warningBody,
            "Xác nhận Thiết lập lại Hệ điều hành Tự động",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (confirm != MessageBoxResult.Yes)
        {
            AppendLog("Người dùng đã hủy xác nhận thiết lập lại hệ điều hành.");
            return;
        }

        IsBusy = true;
        try
        {
            StatusMessage = "Đang chuẩn bị kịch bản tự động và kích hoạt thiết lập lại hệ điều hành...";
            var progress = new Progress<string>(msg =>
            {
                AppendLog(msg);
                StatusMessage = msg;
            });

            var (success, message) = await _resetService.ExecuteAutomatedResetAsync(options, progress);
            AppendLog(message);
            StatusMessage = message;

            MessageBox.Show(
                message,
                success ? "Đã kích hoạt Thiết lập lại HĐH" : "Không thể kích hoạt tự động",
                MessageBoxButton.OK,
                success ? MessageBoxImage.Information : MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi kích hoạt Reset: {ex.Message}";
            AppendLog($"[LỖI] {ex.Message}");
            MessageBox.Show(ex.Message, "Lỗi thiết lập lại hệ điều hành", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void LaunchManualWizard()
    {
        var (success, message) = _resetService.LaunchNativeSystemResetWizard();
        AppendLog(message);
        StatusMessage = message;
        if (!success)
        {
            MessageBox.Show(message, "OS USB Toolkit", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AppendLog(string msg)
    {
        _logBuffer.AppendLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
        OnPropertyChanged(nameof(LogOutput));
    }
}
