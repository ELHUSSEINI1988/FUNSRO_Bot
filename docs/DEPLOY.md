# ĐÓNG GÓI & PHÂN PHỐI — FunSro

Tài liệu này mô tả hai cách phân phối FunSro và cách chúng được tạo ra. Cấu hình nhiều nhân vật
(profile/instance) nằm ở [`MULTI_INSTANCE.md`](MULTI_INSTANCE.md).

---

## 1. Hai bản phân phối

| Bản | Thành phần | Dùng khi nào |
|---|---|---|
| **Một tệp** `dist\FunSro-full-<version>.exe`, `dist\FunSro-lite-<version>.exe` | 1 tệp duy nhất (~60–70 MB): bootstrapper + payload self-contained nén sẵn | Gửi/copy cho người khác, cài mới, máy đích **không có .NET 8** |
| **Thư mục** `dist-portable-full\`, `dist-portable-lite\` | `FunSro.exe` nhỏ (~80 KB) + `App\<id>\` đã bung sẵn | Antivirus/Defender chặn tệp tự bung, hoặc muốn chạy trực tiếp từ thư mục |

Cả hai edition (`Full` có Item Mall, `Lite` không có) dùng chung một mã nguồn và cùng một cách
quản lý cấu hình. Script đóng gói tạo đúng một edition mỗi lần chạy:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -Edition Full
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -Edition Lite
```

Mỗi edition cần `Build\` được build đúng edition đó (script tự kiểm tra và từ chối nếu sai; bỏ
`-SkipBuild` để script tự build).

> Vì sao không dùng `dotnet publish -p:PublishSingleFile` cho chính ứng dụng: plugin/botbase được
> nạp bằng `Assembly.LoadFrom` từ `Data\Plugins`, mỗi plugin mang theo bản copy `FunSro.Core.dll`.
> Gộp Core vào một tệp sẽ tạo hai bản Core trong tiến trình → sai type identity → plugin không chạy.
> Ngoài ra `Client.Library.dll` (native x86) phải là tệp thật trên đĩa để inject vào game client.

---

## 2. Cấu trúc sau khi chạy

```
FunSro\                        ← thư mục bạn giữ/copy
  FunSro.exe                   ← bootstrapper (~80 KB bản thư mục, ~60–70 MB bản 1 tệp)
  App\
    <payload-id>\             ← ứng dụng đã bung (FunSro.exe, DLL, Data\, Client.Library.dll)
  Instances\
    TN_SiKuLa__3\             ← cấu hình + log riêng của instance
    TN_SiKuLa__4\
  update\                     ← settings.json + backup launcher (dùng chung mọi instance)
```

- `App\<payload-id>\` do **bootstrapper quản lý**: nó bung khi thiếu, thay khi payload đổi, và xoá
  bản cũ (best-effort, bỏ qua thư mục đang được bot khác dùng).
- **Không ghi gì vào `App\`**: mọi thứ của người dùng nằm trong `Instances\` (hoặc `User\` nếu chạy
  không có `--instance`). Vì vậy cập nhật không bao giờ mất cấu hình.
- `payload-id` = 8 ký tự đầu SHA-256 của payload, in ra ở cuối script build.

Chạy lần đầu bằng bản 1 tệp sẽ tạo `App\` (giải nén) và `Instances\<tên>` (khi dùng `--instance`).

---

## 3. Build bản phân phối

```powershell
cd "E:\DeepSeek\Sro Bot\FunSro"

# Đầy đủ: build solution + publish self-contained + payload + 2 bản phân phối
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1

# Chỉ đóng gói lại từ Build\ hiện có (không build lại solution)
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -SkipBuild

# Bản nhẹ (không kèm .NET runtime, ~4 MB) — máy đích cần .NET 8 Desktop Runtime x86
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -FrameworkDependent

# Chỉ tạo bản thư mục (bỏ qua FunSro.exe một tệp)
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -NoPayload

# Giữ lại thư mục trung gian packaging\ để điều tra
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -KeepWork
```

| Tham số | Ý nghĩa |
|---|---|
| `-Configuration` | `Release` (mặc định) hoặc `Debug` |
| `-Edition` | `Full` (mặc định) hoặc `Lite` |
| `-SkipBuild` | Dùng `Build\` hiện có, không chạy MSBuild cho solution |
| `-FrameworkDependent` | Payload không kèm runtime (~4 MB thay vì ~60–70 MB) |
| `-NoPayload` | Không tạo tệp một-tệp, chỉ làm mới thư mục portable của edition |
| `-KeepWork` | Giữ `packaging\publish`, `packaging\app`, `packaging\payload.zip` |

Script làm các bước:

1. `MSBuild /restore` solution (`Release`, `x86`) → `Build\` (C# + `Client.Library.dll` C++).
2. `MSBuild /t:Publish` cho `Application\FunSro\FunSro.csproj` với
   `RuntimeIdentifier=win-x86`, `SelfContained=true`, `DebugType=None`, xuất vào `packaging\publish\`.
   `FunSro.Updater` được publish cùng cách để bản payload không phụ thuộc .NET trên máy đích.
3. Ghép `packaging\app\`: publish + `Build\Data\**` (plugins, botbases, languages, town scripts) +
   `Client.Library.dll`; bỏ `.pdb`.
4. Nén `packaging\payload.zip` (deflate tối ưu) → tính `payload-id`.
5. Build `tools\bootstrapper\FunSro.Bootstrapper.csproj` **có** payload → `dist\FunSro-<edition>.exe`.
6. Build cùng project **không** payload → `dist-portable-<edition>\FunSro.exe`, bung sẵn `App\<id>\`, thêm
   `Launch.cmd`, `README.txt`, `Instances\`.

**Yêu cầu build**

- Visual Studio 2022/2026 (hoặc Build Tools) có C++ workload — giống `build.ps1`.
- Lần build self-contained đầu tiên cần mạng để tải runtime pack
  `Microsoft.WindowsDesktop.App.Runtime.win-x86` + `Microsoft.NETCore.App.Runtime.win-x86` từ NuGet
  (~40–60 MB, lưu vào `%USERPROFILE%\.nuget\packages`). Các lần sau dùng cache.
- Đĩa tạm: ~150–200 MB trong `packaging\` (script tự xoá khi xong, trừ `-KeepWork`).

**Thời gian tham khảo** (máy dev hiện tại): publish 1–3 phút, nén payload 1–2 phút, build bootstrapper
10–30 giây.

---

## 4. Chạy

```powershell
# Một bot, cấu hình chung (User\):
.\FunSro.exe

# Nhiều nhân vật, mỗi instance cấu hình riêng:
.\FunSro.exe --instance TN_SiKuLa__3
.\FunSro.exe --instance TN_SiKuLa__4

# Bản thư mục:
.\Launch.cmd TN_SiKuLa__3
```

Tham số của bootstrapper (không chuyển tiếp cho ứng dụng):

| Tham số | Ý nghĩa |
|---|---|
| `--home <dir>` | Thư mục gốc chứa `App\` và `Instances\` (mặc định: thư mục của `FunSro.exe`) |
| `--app-dir <dir>` | Chạy trực tiếp một thư mục ứng dụng đã bung, không giải nén |
| `--extract-only` | Chỉ giải nén payload rồi thoát (dùng để kiểm tra/sửa) |
| `--force` | Xoá `App\<id>` hiện có và giải nén lại |

Mọi tham số khác (`--instance`, `-p`, `-c`, `--launch-client`…) được chuyển nguyên cho ứng dụng.

---

## 5. Cập nhật

FunSro **tự cập nhật** từ GitHub Releases (chi tiết: [`UPDATER.md`](UPDATER.md)):

- Sau khi cửa sổ chính hiện, bot kiểm tra `latest-<edition>.json` (một lần, chạy nền). Có bản mới thì
  hiện hộp thoại xác nhận kèm ghi chú và dung lượng; người dùng có thể **Update now / Later / Skip**.
- Menu **Tools → Check for updates** để kiểm tra tay.
- Sau khi xác nhận: tải vào `<home>\update\`, kiểm tra **SHA-256 + size**, rồi:
  - bản 1 tệp: backup `FunSro.exe` cũ vào `update\backup\` và thay bằng bản mới;
  - bản thư mục: giải nén `App\<id mới>\` (giữ `App\` cũ cho tới lần launcher dọn).
- Khởi động lại launcher; **`Instances\` không bị thay đổi**.

Cấu hình tại `<home>\update\settings.json`:

```json
{ "feedUrl": "", "checkOnStartup": true, "skippedVersion": "" }
```

| Bản | Cập nhật thủ công (nếu cần) |
|---|---|
| Một tệp | Thay `FunSro.exe` bằng bản mới. Lần chạy sau tự bung `App\<id-mới>\`, xoá `App\<id-cũ>\` |
| Thư mục | Thay `dist-portable-<edition>\App\<id>\` (và `FunSro.exe` nếu có) bằng bản mới; giữ `Instances\` |

- Bản cũ của `App\` chỉ bị xoá khi không còn bot nào chạy từ đó. Nếu xoá thất bại, lần khởi động sau
  sẽ thử lại.
- Updater cũ (đọc `User\BotUpdate.json`, tải zip và sửa `App\`) **đã được gỡ**; không còn hai cơ chế
  cùng sửa tệp. Tệp `User\BotUpdate.json` cũ (nếu có) không còn được đọc và có thể xoá.

---

## 6. Chuyển từ bản cũ (Build\) sang bản đóng gói

Bản cũ chạy `FunSro\Build\FunSro.exe` và dùng `Build\User\` (`Profiles.rs`, `<Profile>.rs`,
`<Profile>\`). Bản đóng gói dùng `<home>\User\` hoặc `<home>\Instances\<tên>\`.

**Cách 1 — giữ nguyên một bot, chuyển sang bản 1 tệp**

1. Copy `FunSro\Build\User\` → cạnh `dist\FunSro-<edition>.exe` thành `User\`.
2. Chạy `dist\FunSro-<edition>.exe` (không tham số). Bot dùng `User\` như trước.

**Cách 2 — tách thành từng instance theo nhân vật**

1. Copy `Build\User` → cạnh `FunSro.exe` thành `User\` (để làm nguồn seed).
2. Chạy `FunSro.exe --instance TN_3 --copy-from TN_3` cho từng profile cũ.
   Bot copy `User\TN_3.rs`, `User\TN_3\autologin.data` và toàn bộ cấu hình nhân vật
   (`User\TN_3\<char>.rs`, `Configurations\`) sang `Instances\TN_3\`.
3. Kiểm tra bot chạy đúng, sau đó có thể xoá `User\` (hoặc giữ làm backup).
4. Từ đó mỗi nhân vật chạy bằng `FunSro.exe --instance <tên>`.

> `--copy-from` nhận tên **instance** (`Instances\<tên>\`) hoặc tên **profile cũ**
> (`User\<tên>.rs`) — cả hai đều được.

---

## 7. Antivirus / SmartScreen

Bootstrapper tự bung tệp và ứng dụng inject `Client.Library.dll` vào game — hai hành vi mà
Defender/AV thường chấm điểm rủi ro.

- Thêm thư mục chứa `FunSro.exe` vào **Exclusions** của Defender.
- Nếu bị chặn hẳn, dùng **bản thư mục** (`dist-portable-<edition>\`): không có tệp tự bung, chỉ có `FunSro.exe`
  nhỏ chạy `App\<id>\FunSro.exe`.
- Bản một tệp chưa ký số nên SmartScreen có thể hỏi "Windows protected your PC" — chọn
  *More info → Run anyway*, hoặc ký số nếu phát hành rộng.

---

## 8. Kiểm chứng nhanh

```powershell
# 1. Kích thước/kết quả build (script in ra bảng ở cuối)
Get-ChildItem dist, dist-portable | Select-Object Name, Length

# 2. Bootstrapper giải nén đúng?
New-Item -ItemType Directory "$env:TEMP\funsro-deploy-test" -Force | Out-Null
Copy-Item (Get-ChildItem dist\FunSro-full-*.exe | Sort-Object LastWriteTime | Select-Object -Last 1) "$env:TEMP\funsro-deploy-test\" -Force
& "$env:TEMP\funsro-deploy-test\FunSro.exe" --extract-only
Get-ChildItem "$env:TEMP\funsro-deploy-test\App" -Directory | ForEach-Object {
    "$($_.Name): " + (Get-ChildItem $_.FullName -Recurse -File).Count + " tệp"
}

# 3. Ứng dụng chạy được từ thư mục đã bung (không cần bootstrapper)
$app = (Get-ChildItem "$env:TEMP\funsro-deploy-test\App" -Directory | Select-Object -First 1).FullName
$env:FUNSRO_HOME = "$env:TEMP\funsro-deploy-test"
& "$app\FunSro.exe" --instance TestDeploy
```

Kiểm chứng tự động: [`tools/phase8/Test-Instances.ps1`](../tools/phase8/Test-Instances.ps1)
(chạy trên bản copy, không đụng cấu hình thật).

---

## 9. Gỡ lỗi

| Hiện tượng | Nguyên nhân / cách xử lý |
|---|---|
| Hộp thoại "Không tìm thấy thư mục ứng dụng" | Bản thư mục thiếu `App\<id>\`; chạy `FunSro.exe --extract-only` bằng bản một tệp, hoặc copy lại `App\` |
| Hộp thoại "Thư mục cấu hình đang được một instance khác sử dụng" | Cùng tên `--instance` đang chạy; dùng tên khác hoặc đóng bot kia |
| `FunSro-bootstrap-error.log` xuất hiện cạnh `FunSro.exe` | Chi tiết lỗi giải nén/khởi động (AV chặn, hết đĩa, thiếu tệp) |
| Giải nén lại | `FunSro.exe --force` |
| Kiểm tra payload | `FunSro.exe --extract-only` rồi đếm tệp trong `App\<id>\` |
| Chạy thẳng ứng dụng | `App\<id>\FunSro.exe` — nó tự suy ra `FUNSRO_HOME` từ vị trí (`...\App\<id>\` → thư mục cha của `App`) |
