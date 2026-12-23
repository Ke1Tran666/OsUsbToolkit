# Changelog

Tất cả các thay đổi đáng chú ý của dự án **OS USB Toolkit** sẽ được ghi lại tại tệp này.

Định dạng dựa trên [Keep a Changelog](https://keepachangelog.com/vi/1.1.0/) và tuân theo chuẩn [Semantic Versioning](https://semver.org/).

## [1.1.0] - 2026-12-23

### Thêm mới (Added)
- **Thiết lập lại HĐH tự động (OS Factory Reset / Push-Button Reset):**
  - Thêm phân khu & màn hình mới **Reset HĐH** (`OsResetService`, `OsResetViewModel`, `OsResetView`) hỗ trợ đặt lại Windows 10/11 hoàn toàn tự động.
  - Hỗ trợ 3 chế độ thiết lập lại qua `MDM_RemoteWipe`:
    - *Xóa toàn bộ — Đưa HĐH về mặc định xuất xưởng* (`doWipeMethod`).
    - *Xóa toàn bộ + Làm sạch ổ đĩa chống khôi phục* (`doWipeProtectedMethod`).
    - *Giữ lại tệp cá nhân — Cài lại Windows & xóa ứng dụng* (`doWipePersistUserDataMethod`).
  - **Kiểm tra tiền điều kiện (Preflight Check):** Tự động kiểm tra quyền Administrator, phiên bản Windows, dung lượng trống ổ hệ thống (tối thiểu 10 GB), trạng thái WinRE (`reagentc /info` kèm nút bật WinRE tự động), hỗ trợ WMI `MDM_RemoteWipe`, và trạng thái nguồn điện AC.
  - **Tự động hóa OOBE sau khi Reset (Zero-touch):** Tự động sinh `ResetConfig.xml`, `unattend.xml` và `SetupComplete.cmd` trong `C:\Recovery\OEM\` (tạo tài khoản cục bộ, đặt tên máy, múi giờ, ngôn ngữ, bỏ qua yêu cầu tài khoản Microsoft, tự chạy lại Toolkit chế độ `--mode=postinstall` và dọn tệp OEM).
  - Kích hoạt Reset tự động dưới ngữ cảnh `NT AUTHORITY\SYSTEM` thông qua Scheduled Task.
- **Phát hiện phần mềm đã cài đặt (`SoftwareInstallerService`):**
  - Tự động quét hệ thống/Registry để nhận diện các phần mềm trong danh mục `apps_catalog.json` đã được cài sẵn trên máy, tránh cài đè không cần thiết.
- **Sao lưu từ ổ đĩa / thư mục tùy chỉnh & tự động dò bản sao lưu (`BackupService`):**
  - Hỗ trợ quét và chọn sao lưu dữ liệu từ bất kỳ ổ đĩa hoặc thư mục tùy chỉnh nào (`ScanCustomRootAsync`).
  - Tự động phát hiện các thư mục sao lưu hiện có (`DiscoverBackupLocations`, `IsBackupFolder`) và ánh xạ đúng đường dẫn đích khi khôi phục (`ResolveRestoreDestination`).
- **Kiểm tra file ISO đã tồn tại cục bộ (`IsoDownloadService`):**
  - Nhận diện file ISO đã tải sẵn hoặc đang tải dở (`.part`) trên USB theo mẫu tên tệp (`localFilePattern` trong `iso_catalog.json`, `LocalIsoStatus`, `CheckExistingDirectFile`) để tránh tải trùng lặp.
  - Tự động sắp xếp file tải về theo thư mục chuyên mục (`ISO\Windows`, `ISO\Linux`, `ISO\Rescue`, `OSUSB_Tools\downloads`).
- **Tối ưu RAM thấp & Tự động thích ứng phần cứng (`SystemMemoryOptimizer`):**
  - Hỗ trợ giải phóng Working Set qua Win32 API và tự động nhận diện máy cấu hình thấp (≤ 4 GB RAM).
  - Thêm cờ khởi chạy `--low-mem` và `--software-render`; tự động chuyển sang `RenderMode.SoftwareOnly` trên hệ thống không có tăng tốc DirectX (Tier 0, WinPE, VM, RDP) và giới hạn tốc độ khung hình ở 30 FPS.
  - Bổ sung `BoundedLogBuffer` giới hạn bộ đệm log (tối đa 200 dòng) tránh tăng RAM khi chạy lâu.
- **Kiểm thử tự động (Unit Tests):**
  - Bổ sung bộ test mới `OsResetServiceTests.cs` và mở rộng `BackupServiceTests.cs`, `IsoDownloadServiceTests.cs`, `SoftwareCatalogTests.cs`.

### Cải tiến (Changed)
- **Giao diện OLED Dark mới:** Nâng cấp toàn bộ `ModernTheme.xaml`, `MainWindow.xaml` và các màn hình con (`BackupView`, `DriverView`, `HardwareCheckView`, `IsoDownloadView`, `SoftwareView`, `UsbIsoView`) với bố cục Sidebar phân khu rõ ràng và nút **"Khởi chạy lại với quyền Admin"**.
- **Hiệu năng mạng & sao lưu:**
  - Chuyển sang `SocketsHttpHandler` dùng chung (connection pooling) cho `IsoDownloadService` và `DriverManagerService`.
  - Dùng `ArrayPool` và giới hạn tần suất cập nhật tiến trình (120ms throttling) trong `BackupService` và `IsoDownloadService`.
  - Bật cấu hình .NET 8 GC tối ưu RAM thấp (`ServerGarbageCollection=false`, `RetainVMGarbageCollection=false`, `GarbageCollectionAdaptationMode=1`, `TieredPGO=true`) và đóng băng (`Freeze`) toàn bộ tài nguyên WPF khi khởi động.
- **Trải nghiệm phát triển (Developer Experience):**
  - Chỉ áp dụng `app.manifest` (`requireAdministrator`) ở cấu hình `Release`, cho phép chạy trực tiếp bằng `dotnet run` hoặc **F5** trong VS Code mà không bị lỗi UAC ở chế độ `Debug`.
  - Cập nhật hướng dẫn chạy trực tiếp từ mã nguồn trong `README.md`.

### Sửa lỗi (Fixed)
- Giải phóng triệt để các đối tượng WMI (`ManagementBaseObject`, `ManagementObjectCollection`) trong `HardwareScannerService` và `UsbDriveService` để ngăn rò rỉ bộ nhớ unmanaged.

---

## [1.0.0] - 2026-12-03

### Thêm mới (Added)
- Phát hành phiên bản đầu tiên của **OS USB Toolkit** (.NET 8 WPF Desktop App + WinPE CLI):
  - **Quản lý USB & Đa file ISO (Ventoy):** Khởi tạo cấu trúc USB Toolkit, cấu hình `ventoy/ventoy.json`, sinh `autounattend.xml` (hỗ trợ Bypass TPM 2.0 / Secure Boot / RAM) và `win_postinstall_hook.zip`.
  - **Tải ISO trực tiếp về USB:** Hỗ trợ danh mục Windows, Linux, Rescue ISO kèm kiểm chứng SHA-256.
  - **Kiểm tra tương thích phần cứng:** Quét CPU, RAM, SSD/HDD, GPT/MBR, UEFI/Legacy, TPM 2.0, Secure Boot, GPU và đề xuất bản HĐH phù hợp.
  - **Sao lưu & Khôi phục dữ liệu:** Sao lưu thư mục người dùng, Bookmarks Chrome/Edge, cấu hình Wi-Fi, kiểm chứng toàn vẹn SHA-256 và khôi phục 1-click.
  - **Cài đặt Driver (Hybrid):** Cài driver mạng offline (`pnputil`), Windows Update Driver API, hỗ trợ SDIO và script Linux `post_install.sh`.
  - **Cài đặt phần mềm thiết yếu (Hybrid):** Cài đặt hàng loạt im lặng qua WinGet (Online) hoặc bộ cài `.exe`/`.msi` trên USB (Offline).
  - **Công cụ WinPE CLI (`OsUsbWinPE.exe`):** Hỗ trợ chạy kiểm tra phần cứng & cứu hộ trong môi trường WinPE không cần DirectX.
  - Script đóng gói bản self-contained `win-x64` (`scripts/publish-usb.ps1`).
