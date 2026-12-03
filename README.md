# OS USB Toolkit — Bộ Công Cụ Cài Đặt Hệ Điều Hành Đa Năng Trên USB

Bộ giải pháp trọn gói bằng **C# (.NET 8 WPF + WinPE CLI)** kết hợp **Ventoy** giúp biến một chiếc USB thành công cụ cài đặt & triển khai hệ điều hành chuyên nghiệp:

- **Đa file ISO (Windows & Linux):** Hỗ trợ chép nhiều file `.iso` (Windows 10/11, Ubuntu, Fedora, Linux Mint, WinPE cứu hộ) trên cùng một USB (UEFI + Legacy BIOS), tự động sinh cấu hình `ventoy/ventoy.json`, `autounattend.xml` (có tùy chọn Bypass TPM 2.0 / Secure Boot / RAM) và gói `win_postinstall_hook.zip`.
- **Kiểm tra cấu hình phù hợp:** Quét CPU, RAM, SSD/HDD, chuẩn phân vùng GPT/MBR, UEFI/Legacy, TPM 2.0, Secure Boot, GPU và chấm điểm gợi ý bản HĐH tối ưu nhất cho từng máy.
- **Sao lưu & Khôi phục dữ liệu:** Tự động quét thư mục người dùng (`Desktop`, `Documents`, `Downloads`, `Pictures`, Bookmarks Chrome/Edge), cấu hình Wi-Fi và driver hiện có; kiểm tra dung lượng trống, kiểm chứng toàn vẹn **SHA-256** và khôi phục 1-click sau khi cài HĐH mới.
- **Tự động tải & cài đặt Driver (Hybrid):** Ngay sau khi cài Windows xong, tự mở chế độ `--mode=postinstall`, ưu tiên cài driver mạng offline trên USB (`pnputil`) nếu mất mạng, sau đó tự động tải & cài đầy đủ driver qua **Windows Update Driver API** (và hỗ trợ cắm thêm **SDIO**). Hỗ trợ cả Linux qua `OSUSB_Tools/linux/post_install.sh`.
- **Cài đặt phần mềm cơ bản (Hybrid):** Cài đặt hàng loạt im lặng (silent install) bộ phần mềm thiết yếu (Chrome, EVKey, LibreOffice, SumatraPDF, 7-Zip, Everything, Visual C++ Runtime, .NET 8, VLC, Zalo...) qua **WinGet** (Online) hoặc file `.exe`/`.msi` trên USB (Offline).

## Cấu trúc dự án

- `src/OsUsbToolkit.Core` — Thư viện lõi (Models, Services, Assets `os_profiles.json`, `apps_catalog.json`, `linux_post_install.sh`).
- `src/OsUsbToolkit.App` — Ứng dụng giao diện desktop **.NET 8 WPF** (`OsUsbToolkit.exe`).
- `src/OsUsbToolkit.WinPE` — Công cụ cứu hộ & kiểm tra cấu hình chạy trong môi trường **WinPE** không cần DirectX (`OsUsbWinPE.exe`).
- `tests/OsUsbToolkit.Core.Tests` — Bộ kiểm thử tự động xUnit.
- `scripts/publish-usb.ps1` — Script đóng gói bản phân phối self-contained `win-x64` sẵn sàng chép lên USB.

## Hướng dẫn build & đóng gói lên USB

```powershell
# 1. Build & chạy unit test
dotnet build OsUsbToolkit.sln -c Release
dotnet test OsUsbToolkit.sln -c Release

# 2. Đóng gói bản self-contained vào dist\OSUSB_Tools\
powershell -ExecutionPolicy Bypass -File .\scripts\publish-usb.ps1
```

Sau khi đóng gói, chạy `dist\OSUSB_Tools\OsUsbToolkit.exe` (quyền Administrator) -> chọn USB -> cài Ventoy -> bấm **Khởi tạo cấu trúc USB Toolkit** -> thêm các file ISO Windows/Linux của bạn.
