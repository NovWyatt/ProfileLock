# ProfileLock — Ứng dụng Windows khóa Profile Trình Duyệt (Brave / Chrome / Edge)

[![CI](https://github.com/NovWyatt/ProfileLock/actions/workflows/ci.yml/badge.svg)](https://github.com/NovWyatt/ProfileLock/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/NovWyatt/ProfileLock?sort=semver&label=Release)](https://github.com/NovWyatt/ProfileLock/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Ứng dụng Windows thuần (`ProfileLock.exe`, một tệp thực thi duy nhất, **không cần cài Extension** vào trình duyệt) giúp khóa riêng profile trình duyệt bạn đang sử dụng bằng mật khẩu (`PBKDF2-SHA256`, 600.000 vòng). Khi profile đã khóa, bất kỳ ai cố mở profile của bạn sẽ bị chặn ngay lập tức và buộc nhập mật khẩu; họ vẫn có thể mở **chế độ Khách (Guest Mode)** hoặc **chuyển sang profile trình duyệt khác**.

## Tính năng chính
- **Không cài gì vào trình duyệt**: không có biểu tượng extension hay mục gì trong `brave://extensions` / `chrome://extensions` để người khác gỡ bỏ.
- **Chặn cửa sổ khóa tức thì & không lọt tiếng tab YouTube**: theo dõi cửa sổ qua Win32 `SetWinEventHook` + `PKEY_AppUserModel_ID` và kiểm tra vòng đời bằng `IsWindow`. Khi khóa hoặc có người mở trái phép lúc không có cửa sổ Khách/Profile khác đang chạy, ứng dụng dừng sạch tiến trình trình duyệt (kể cả tiến trình nền / âm thanh) để tab YouTube không thể tiếp tục phát ngầm; khi có cửa sổ Khách/Profile khác đang mở, ứng dụng chỉ đóng riêng cửa sổ profile bị khóa.
- **Màn hình mở khóa native Windows (`UnlockGateForm`)**: nhập mật khẩu để mở lại đúng profile, hoặc bấm mở **chế độ Khách (Guest Mode)** / chọn **Profile khác** từ `Local State`.
- **Nhiều cách khóa nhanh**: phím tắt toàn Windows **`Ctrl+Alt+L`**, tự khóa khi nhấn **`Win+L`**, tự khóa sau `N` phút nhàn rỗi (`GetLastInputInfo`), hoặc bấm nút Khóa trên khay hệ thống.
- **Bảo vệ bằng mật khẩu khi thoát app, tắt Watchdog hoặc gỡ profile khỏi danh sách**.

## Cài đặt & Sử dụng (không cần quyền Admin)

Yêu cầu **.NET 8 Desktop Runtime (x64)** trên Windows 10/11.

1. Tải **`ProfileLock.exe`** từ trang [Releases](https://github.com/NovWyatt/ProfileLock/releases/latest) (hoặc chạy **`install.bat`** từ mã nguồn để tự build & đăng ký khởi động cùng Windows).
2. Mở Brave / Chrome / Edge tại đúng profile bạn muốn bảo vệ.
3. Trong cửa sổ **ProfileLock**, bấm **`+ Thêm Profile trình duyệt đang mở`** → chọn profile của bạn → đặt mật khẩu.
4. Khi rời khỏi máy: nhấn **`Ctrl+Alt+L`** (hoặc khóa máy **`Win+L`**).

## Build & Test từ mã nguồn

```powershell
dotnet test companion/ProfileLock.sln -c Release
dotnet publish companion/ProfileLock.Tray/ProfileLock.Tray.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o dist
```

## Gỡ cài đặt

Bấm đúp **`uninstall.bat`** (hoặc chạy `.\uninstall.ps1 -RemoveState` trong PowerShell để xóa luôn tệp lưu trạng thái `%LOCALAPPDATA%\ProfileLock\state.json`).
