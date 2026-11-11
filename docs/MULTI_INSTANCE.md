# NHIỀU INSTANCE / NHIỀU NHÂN VẬT — FunSro

Chạy nhiều bot cùng lúc cho nhiều nhân vật: **không cần clone thư mục bot**. FunSro đã tách cấu
hình theo profile và theo nhân vật; chỉ cần cho mỗi bot một thư mục cấu hình riêng bằng
`--instance <tên>`.

---

## 1. TL;DR

```powershell
FunSro.exe --instance TN_SiKuLa__3
FunSro.exe --instance TN_SiKuLa__4
```

- Mỗi instance có `Instances\<tên>\` riêng: profile, cấu hình nhân vật, `autologin.data`, log.
- Chạy chung một bản ứng dụng (`App\<id>\`), chung `Data\` (plugins/botbases/languages).
- Cập nhật 1 lần cho tất cả; backup/xoá theo từng nhân vật chỉ là copy/xoá 1 thư mục.
- Không thể chạy 2 bot cùng một tên instance (thư mục bị khoá).

---

## 2. Cấu hình nằm ở đâu

`Kernel.UserPath` là gốc cấu hình của một instance. Với `--instance TN3` nó là
`<home>\Instances\TN3\`; khi chạy không có `--instance` nó là `<home>\User\` (cách cũ).

| Lớp | Tệp (tương đối trong `UserPath`) | Nội dung |
|---|---|---|
| Instance | `Profiles.rs` | danh sách profile + profile đang chọn + có hiện hộp chọn profile không |
| Profile | `<Tên>\<Tên>.rs` | thư mục game, client type, division/gateway, proxy/bind IP, bật auto login, ngôn ngữ, theme, plugin tắt, Start bot… |
| Tài khoản | `<Tên>\autologin.data` | danh sách account/password (blowfish) |
| Nhân vật | `<Tên>\<TênChar>.rs` | training area, skill, buff, party, lure… của từng nhân vật |
| Nhiều bộ hành vi | `<Tên>\Configurations\<TênChar>\<bộ>.rs` + `selected.config` | vd "train", "job" cho cùng một nhân vật |
| Log | `Logs\<TênChar>\<ngày>.txt`, `Logs\Environment\`, `Logs\Exceptions\`, `Logs\Update\` | tách theo nhân vật/loại |
| Ưu tiên cập nhật | `BotUpdate.json`, `BotUpdatePreference.json` | chỉ khi bật updater |

Trong bảng trên `<Tên>` là **tên instance** (cũng là tên profile).

> Vì vậy một nhân vật = một profile = một instance. Hai bot **không** được dùng chung một
> `UserPath`; đó là lý do có khoá `.instance.lock`.
>
> Cấu hình **cập nhật** không nằm trong profile: nó ở `<home>\update\settings.json` và dùng chung cho
> mọi instance (xem [`UPDATER.md`](UPDATER.md)).

---

## 3. Chạy nhiều nhân vật

### Cách 1 — shortcut / lệnh

```powershell
# Bản 1 tệp hoặc bản thư mục đều dùng chung cú pháp
.\FunSro.exe --instance TN_SiKuLa__3
.\FunSro.exe --instance TN_SiKuLa__4

# Kèm tự mở game client và chọn nhân vật theo tên
.\FunSro.exe --instance TN_SiKuLa__3 --launch-client -c TN_SiKuLa__3
```

Tạo shortcut cho từng nhân vật (chuột phải → New → Shortcut):

```
"D:\FunSro\FunSro.exe" --instance TN_SiKuLa__3
```

### Cách 2 — bản thư mục có sẵn `Launch.cmd`

```cmd
Launch.cmd TN_SiKuLa__3
Launch.cmd TN_SiKuLa__4
```

`Launch.cmd` gọi `FunSro.exe --instance <tên>`; không truyền tên thì chạy như bản một bot.

### Cách 3 — script khởi động tất cả

```powershell
# Start-All.ps1 đặt cạnh FunSro.exe
$root = Split-Path $MyInvocation.MyCommand.Path
$characters = 'TN_SiKuLa__1', 'TN_SiKuLa__3', 'TN_SiKuLa__4'

foreach ($name in $characters) {
    Start-Process -FilePath (Join-Path $root 'FunSro.exe') -ArgumentList '--instance', $name
    Start-Sleep -Seconds 3   # giãn cách để tránh tranh chấp tài nguyên lúc khởi động
}
```

---

## 4. Lần chạy đầu của một instance

Khi `Instances\<tên>\` chưa tồn tại, bot tự tạo và **seed** cấu hình theo thứ tự:

1. `--copy-from <nguồn>` (nếu có):
   - `Instances\<nguồn>\` nếu tồn tại, hoặc
   - profile cũ `<home>\User\<nguồn>.rs` (di chuyển từ bản trước).
   Sao chép cả tệp profile `<nguồn>.rs`, thư mục cấu hình nhân vật `<nguồn>\` (autologin + các
   `<char>.rs` + `Configurations\`).
2. `<home>\User\Default.rs` nếu là bản cài cũ có profile mẫu.
3. Profile đang được chọn trong `<home>\User\Profiles.rs` (bản cũ).
4. Instance khác đã tồn tại (dùng làm mẫu).
5. Không có gì để seed → profile trống; mở **Config** để chọn thư mục Silkroad lần đầu.

Ví dụ chuyển từ bản cũ (đang dùng `User\TN_3.rs`) sang instance:

```powershell
.\FunSro.exe --instance TN_3 --copy-from TN_3
```

Sau đó mọi thay đổi nằm trong `Instances\TN_3\`; `User\` cũ không còn được đọc (có thể giữ làm
backup rồi xoá).

---

## 5. Khoá instance

- Khi khởi động, bot mở `<UserPath>\.instance.lock` với `FileShare.None` và giữ tới khi thoát.
- Bot thứ hai dùng cùng `UserPath` sẽ báo:
  *"Thư mục cấu hình đang được một instance khác sử dụng"* và dừng — thay vì ghi đè cấu hình của
  nhau.
- Không cần xoá khoá sau khi crash: Windows tự nhả khoá khi tiến trình chết; tệp `.instance.lock`
  còn lại chỉ là ghi chú (pid/thời gian), không chặn lần chạy sau.

---

## 6. Backup, nhân bản, xoá

| Việc | Cách làm |
|---|---|
| Backup 1 nhân vật | Copy `Instances\<tên>\` (vài chục KB – vài MB; log nằm trong `Logs\`) |
| Nhân bản sang nhân vật khác | `FunSro.exe --instance Mới --copy-from Cũ` |
| Xoá 1 nhân vật | Đóng bot của nhân vật đó rồi xoá `Instances\<tên>\` |
| Chuyển sang máy khác | Copy `FunSro.exe` + `Instances\<tên>\` (bản 1 tệp) hoặc cả `dist-portable\` |

---

## 7. Lưu ý tài nguyên

- Mỗi instance là một tiến trình .NET WinForms: ~150–300 MB RAM; mỗi game client thêm ~0,5–1 GB.
  4 nhân vật ≈ 4–6 GB RAM.
- Proxy nội bộ của mỗi bot tự chọn cổng trống trong `33673–39999` (`Game.Start`), nên không đụng nhau.
- Tệp tạm của loader đặt theo PID game (`%TEMP%\FunSro_<pid>.tmp`), không đụng nhau.
- `Data\` (plugins, botbases, languages, scripts) là **chỉ đọc** khi chạy: nhiều instance dùng chung
  an toàn.
- Log của mỗi instance tách theo `UserPath`, không còn ghi chung một tệp.

---

## 8. Tham số dòng lệnh liên quan

| Tham số | Tác dụng |
|---|---|
| `--instance <tên>` | `UserPath = <home>\Instances\<tên>`, profile mặc định = `<tên>`, bỏ qua hộp chọn profile |
| `--copy-from <tên>` | Seed cấu hình từ instance/profile khác khi tạo instance mới |
| `--user-dir <đường dẫn>` | Chỉ định thẳng `UserPath` (dùng cho test hoặc bố cục tùy biến) |
| `-p, --profile <tên>` | Chọn profile; **được ưu tiên hơn** tên instance |
| `-c, --character <tên>` | Chọn nhân vật trước khi đăng nhập |
| `--launch-client` / `--launch-clientless` | Chạy kèm game client / chỉ clientless |

`<home>` là thư mục chứa `FunSro.exe` (và `App\`); bootstrapper truyền nó qua biến môi trường
`FUNSRO_HOME`. Nếu chạy thẳng `App\<id>\FunSro.exe`, bot tự suy ra `<home>` từ vị trí thư mục.

---

## 9. Sự cố thường gặp

| Hiện tượng | Cách xử lý |
|---|---|
| "Thư mục cấu hình đang được một instance khác sử dụng" | Đang có bot cùng tên; đổi `--instance` hoặc đóng bot kia |
| Hai bot cùng đăng nhập một nhân vật | Mỗi nhân vật chỉ nên một instance; log sẽ ghi chung tệp và hành vi game xung đột |
| Hộp chọn profile vẫn hiện dù đã dùng `--instance` | Kiểm tra `Instances\<tên>\Profiles.rs` có `FunSro.ShowProfileDialog{False}`; nếu không, sửa hoặc xoá tệp để bot seed lại |
| Đổi tên instance | Đổi tên **và** đổi tên thư mục `Instances\<cũ>` → `<mới>`, cùng tệp `<cũ>.rs` → `<mới>.rs`; hoặc tạo mới bằng `--copy-from` |
| Quên mật khẩu auto login | `autologin.data` nằm trong `Instances\<tên>\`; xoá để nhập lại |
