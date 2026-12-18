# BUILD & VERIFY — FunSro

Hướng dẫn build và kiểm chứng FunSro trên máy phát triển hiện tại.

## 1. Môi trường

| Thành phần | Trạng thái |
|---|---|
| .NET SDK | `10.0.402` — build các project `net8.0-windows` |
| Visual Studio | **Build Tools 2026 18.11** tại `C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools` |
| MSVC | **14.51.36231** — toolset **v145** (không có v143) |
| Windows SDK | **10.0.26100.0** |
| MSBuild | `...\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe` (18.11) |
| Game client để test | `E:\Silkroad Origin` (iSRO), `E:\SRO Lac Viet 100` |

> Project C++ ghi `PlatformToolset=v143`, nhưng VS 2026 chỉ cài **v145**. Các script bên dưới tự
> phát hiện và truyền `/p:PlatformToolset=v145`; **không sửa `.vcxproj`**.

## 1b. Quy trình release candidate duy nhất (canonical)

Release/preview packages are built **only** with `build.ps1` (MSBuild). Raw `dotnet build`,
`tools\Build-All.ps1`, and manually copied DLL sets are not release inputs.

```powershell
cd "<thư mục repo>"

# One canonical Release/x86 build command, aligned with version.json and Directory.Build.props.
powershell.exe -ExecutionPolicy Bypass -File .\build.ps1 `
  -Configuration Release -Edition Full -Clean -DoNotStart
```

`build.ps1` now fails the build if required language, town-script, navigation or branding data is
missing; preserves those tracked assets across `-Clean`; removes the generated duplicate
`FunSro.Core.dll/.pdb` from `Data\Plugins`; and verifies the version.json-aligned assembly
identities of Core, Training and Protection. After staging an immutable candidate, the mandatory
gate is:

```powershell
powershell.exe -ExecutionPolicy Bypass -File .\tools\ReleaseValidation.ps1 `
  -ReleasePath "<artifacts\Stage-...>" -BuildPath "<isolated build output>" -StrictMode `
  -SourceRoot . -BuildLogPath .\build.log `
  -RunStartupSmokeTest -RequireStartupAcceptance `
  -EvidenceDirectory "<artifacts\Stage-...>\evidence"
```

A `NOT_TESTED` stage is never reported as a pass. Production promotion still requires the exact
live-tested payload, the verified rollback baseline and the owner-authorized deployment step.

## 2. Build (hai edition)

FunSro có hai **edition** build từ cùng một mã nguồn:

| Edition | Nội dung | Khi nào |
|---|---|---|
| `Full` (mặc định) | Đầy đủ, có Item Mall (F10) | Bản phát hành chính |
| `Lite` | **Không có Item Mall**: tab UI, auto-buy và toàn bộ `VipRepairMall` bị loại khỏi build (`#if LITE`) | Bản rút gọn |

```powershell
cd "<thư mục repo>"

# Build toàn solution (C# + C++ loader) cho một edition
powershell -ExecutionPolicy Bypass -File build.ps1 -Edition Full   -DoNotStart -Configuration Release
powershell -ExecutionPolicy Bypass -File build.ps1 -Edition Lite   -DoNotStart -Configuration Release

# Build lại từ đầu (giữ nguyên Build\User, Build\Data\Languages, Build\Data\Scripts)
powershell -ExecutionPolicy Bypass -File build.ps1 -Edition Lite -Clean -DoNotStart -Configuration Release
```

- `Directory.Build.props` map `-Edition Lite` → hằng `LITE`; toàn bộ mã ItemMall được bọc `#if !LITE`.
- `build.ps1` ghi `Build\.edition`; lần build **đổi edition** sẽ tự `/t:Rebuild` vì MSBuild không
  coi hằng `LITE` là input của bước biên dịch (nếu không sẽ tái sử dụng DLL của edition trước).
- `-Clean` **không** xoá `Build\User`, `Build\Data\Languages`, `Build\Data\Scripts` (đây là dữ liệu
  người dùng và dữ liệu source được track).
- Kiểm tra nhanh edition trong `Build\`: `FunSro.Core.dll` chứa chuỗi `VipRepairMall` = Full.

## 3. Build C# (23 project) — legacy diagnostic only

`tools\Build-All.ps1` uses raw `dotnet build` and is **not** a release path; see section 1b.

```powershell
cd "<thư mục repo>"

powershell -ExecutionPolicy Bypass -File tools\Build-All.ps1
powershell -ExecutionPolicy Bypass -File tools\Build-All.ps1 -Configuration Release

# Cả hai cấu hình trong một lần (lưu ý cú pháp: -File KHÔNG tách "Debug,Release")
powershell -NoProfile -ExecutionPolicy Bypass -Command "& '.\tools\Build-All.ps1' -Configuration Debug,Release -Rebuild"
```

- Tự tìm `*.csproj` (bỏ `obj/bin`), build tuần tự, log vào
  `tools\build-logs\<Configuration>\<Project>.log`.
- Warning/error được đếm **theo project** và **de-duplicate** (MSBuild in lặp; warning của project
  được tham chiếu không bị tính cho project hiện tại).
- Output đi thẳng vào `Build\`, `Build\Data\Plugins`, `Build\Data\Bots` nhờ `OutputPath` trong csproj.

Kết quả Phase 7: **Debug 23/23 OK, Release 23/23 OK, 0 error**; mỗi cấu hình **220 warning nullable**
(chi tiết: [`WARNINGS.md`](WARNINGS.md)).

## 4. Build C++ loader (`Client.Library.dll`)

```powershell
powershell -ExecutionPolicy Bypass -File tools\Build-Loader.ps1
```

- Dò MSBuild: `-MSBuildPath` → `$env:MSBUILD_EXE` → `vswhere` → PATH.
- Tự chọn toolset: nếu không có v143 nhưng có `VC\Tools\MSVC\14.5x` → dùng **v145**.
- Build `Library\FunSro.Loader.Library\FunSro.Loader.Library.vcxproj` với
  `Configuration=Release`, `Platform=x86`, `SolutionDir=<FunSro>/`.
- Kiểm tra output `Build\Client.Library.dll` tồn tại và PE machine `0x014C` (x86).

Kết quả Phase 6: **271.360 bytes, x86, 0 warning**.

Script tự xoá `Client.Library.lib` / `Client.Library.exp` (linker artifact) khỏi `Build` sau khi
build xong; `build.ps1` (MSBuild toàn solution) cũng dọn hai file này.

Nếu máy khác chưa có toolchain:

- Cài Visual Studio Build Tools 2022/2026, workload **Desktop development with C++**
  (MSVC x86/x64 + Windows 10/11 SDK).
- Hoặc build tay:

```powershell
msbuild Library\FunSro.Loader.Library\FunSro.Loader.Library.vcxproj `
  /p:Configuration=Release /p:Platform=x86 /p:SolutionDir="<thư mục repo>/" `
  /p:PlatformToolset=v145 /m
```

Yêu cầu:

- Build **Win32/x86** — game client 32-bit.
- Output phải tên **`Client.Library.dll`** (không phải `FunSro.Loader.Library.dll`) và nằm cạnh
  `FunSro.exe`; `ClientManager` tìm đúng tên này.

## 5. Build toàn solution

```powershell
# Cách chuẩn của repo (MSBuild + /restore)
powershell -ExecutionPolicy Bypass -File build.ps1 -DoNotStart -Configuration Debug

# Hoặc gọi trực tiếp
msbuild FunSro.sln /restore /p:Configuration=Debug /p:Platform=x86 /p:PlatformToolset=v145 /m
```

`build.ps1` đã được sửa để:

- `Set-Location $PSScriptRoot` — chạy được từ thư mục bất kỳ;
- dùng `vswhere -latest -products *` (Build Tools không phải product mặc định);
- thêm `/restore` (C# cần restore targeting pack);
- tự chọn `v145` nếu không có v143;
- đổi tên cũ `FunSro.exe`/`FunSro.sln` → `FunSro.exe`/`FunSro.sln`;
- thoát với mã lỗi khi build fail (trước đây vẫn chạy tiếp);
- xoá `Build\Client.Library.lib/.exp` sau khi build thành công.

Kết quả Phase 7: `build.ps1 -DoNotStart -Configuration Debug` → **0 warning, 0 error**.

## 6. Kiểm chứng sau build

| Script | Việc kiểm tra | Cần gì |
|---|---|---|
| `tools\phase6\Test-BuildOutput.ps1` | Đủ EXE/DLL, 13 plugin, 4 botbase, Data/Languages/Scripts, deps.json, PE x86, `Client.Library.dll` | Đã build |
| `tools\phase6\Test-Smoke.ps1` | Bot khởi động, nạp botbase + dữ liệu game, housekeeping update, Item Mall view dựng dòng sản phẩm, log sạch, đóng sạch | `media.pk2` (không mở game client) |
| `tools\phase6\Test-Loader.ps1` | Payload + Detours của `Client.Library.dll` trong host 32-bit | `Client.Library.dll`, MSVC |
| `tools\phase8\Test-UpdateFlow.ps1` | Manifest từ feed HTTP cục bộ → so version → tải → verify SHA-256 → thay launcher (1 tệp) / giải nén `App\<id>` (portable) → từ chối sai edition, sai checksum, feed thiếu | Đã build C# |
| `tools\phase7\Test-SourceEncoding.ps1` | Mọi file `.cs/.ps1/.md/.json` là UTF-8 hợp lệ và không bị mojibake | — |
| `tools\phase8\Test-Instances.ps1` | `--instance`/`--user-dir`/`--home`, seed profile (kể cả di chuyển từ `User\`), khoá thư mục, `--copy-from`, `Config` chịu tệp hỏng, suy ra home từ `App\<id>\` | Đã build C#, Windows PowerShell |

```powershell
powershell -ExecutionPolicy Bypass -File tools\phase6\Test-BuildOutput.ps1
powershell -ExecutionPolicy Bypass -File tools\phase6\Test-Smoke.ps1
powershell -ExecutionPolicy Bypass -File tools\phase6\Test-Loader.ps1
powershell -ExecutionPolicy Bypass -File tools\phase8\Test-UpdateFlow.ps1
powershell -ExecutionPolicy Bypass -File tools\phase7\Test-SourceEncoding.ps1
powershell -ExecutionPolicy Bypass -File tools\phase8\Test-Instances.ps1
```

- `Test-Smoke.ps1` và `Test-UpdateFlow.ps1` làm việc trên **bản copy** trong `%TEMP%`,
  không sửa `Build\User` thật. Dùng `-KeepTemp` để giữ lại để điều tra.
- `Test-UpdateFlow.ps1` dựng feed `http://127.0.0.1:<port>`; updater chỉ cho phép `http` với loopback.
- `Test-Smoke.ps1` mặc định dùng `E:\Silkroad Origin` + client type `Global`; đổi bằng
  `-GameDirectory` / `-ClientType` nếu test client khác. Test cũng kiểm tra:
  - housekeeping update (tạo staging/backup "cũ" và "mới", xác nhận chỉ mất bản cũ),
  - view **Item Mall** dựng đủ dòng sản phẩm từ dữ liệu game.
- `Test-Loader.ps1` tự dò `vcvars32.bat` qua `vswhere -products *`; có thể truyền `-VcVars <path>`.
  Object file của probe được ghi vào `tools\phase6\bin`, không rơi ra thư mục repo.
- `Test-SourceEncoding.ps1` là nguồn xác nhận encoding: **không** dựa vào `Get-Content` mặc định của
  PowerShell 5.1 (đọc file UTF-8 không BOM bằng ANSI → hiện mojibake giả).

Kết quả Phase 7: BuildOutput, Smoke, Loader (7/7), SourceEncoding — **tất cả PASS**. Kết quả Phase 9: thêm `Test-Instances` (29/29) và `Test-UpdateFlow` (22/22).

## 7. Đóng gói phân phối (1 tệp / thư mục)

```powershell
# Bản 1 tệp + bản thư mục (self-contained, máy đích không cần cài .NET 8)
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1

# Chỉ đóng gói lại, dùng Build\ hiện có
powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -SkipBuild
```

| Hạng mục | Kết quả đo (2026-10-25, Release) |
|---|---|
| `dist\FunSro.exe` (1 tệp, self-contained) | **65,3 MB** (payload `payload.zip` 65,2 MB) |
| `dist-portable\` (thư mục) | 160,3 MB / 646 tệp (ứng dụng đã bung + launcher 80 KB) |
| Ứng dụng sau khi bung | 160,2 MB / 643 tệp; `Data\Plugins` 17 DLL, `Data\Bots` 7 DLL |
| Giải nén lần đầu (`--extract-only`) | ~7 s |
| Khởi động tới khi nạp xong dữ liệu game | ~5–6 s (từ splash) |

Chi tiết cách dùng, cập nhật và xử lý AV: [`DEPLOY.md`](DEPLOY.md).
Cấu hình nhiều nhân vật: [`MULTI_INSTANCE.md`](MULTI_INSTANCE.md).

---

## 8. Ghi chú

- `Build\` là output, không phải source; có thể xoá và build lại (trừ `Build\User` nếu muốn giữ cấu hình).
- `Client.Library.lib` / `.exp` là linker artifact, không cần cho runtime; có thể xoá sau build.
- Không sửa `.sln`, `.csproj`, `.Designer.cs`, `.resx` khi không có yêu cầu rõ ràng.
- `FunSro/AGENTS.md` quy định MSBuild; cả `build.ps1` (MSBuild) và `tools/Build-All.ps1` (dotnet)
  đều cho kết quả 0 error trên máy này.
