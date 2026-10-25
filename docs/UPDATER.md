# Updater — TNBot

> Trạng thái Phase 5: **cơ chế updater đã port xong, build 0 lỗi, mặc định TẮT**.
> Chưa có server/repository phát hành bản cập nhật cho TNBot, nên nguồn cập nhật **để mở**
> (xem mục “Chưa chốt”). Khi có server, chỉ cần điền `User/BotUpdate.json` là chạy.

---

## 1. Kiến trúc

Có **2 kênh** cập nhật, chọn bằng `source` trong `User/BotUpdate.json`:

| `source` | Kênh | Code |
|---|---|---|
| `off` (mặc định) | Không kiểm tra, không gọi mạng | — |
| `signedManifest` | Manifest JSON có **chữ ký ECDSA P-256** + SHA-256 gói, tải → verify → stage → script PowerShell thay file | `Application/TNBot/Update/*` |
| `github` | Updater GitHub cũ (release API + `TNBot.Updater.exe`) | `Application/TNBot/Views/Updater.cs` |

### File trong `Application/TNBot/Update/`

| File | Vai trò |
|---|---|
| `BotUpdateSettings.cs` | Đọc/tạo `User/BotUpdate.json`, enum `UpdateSource`, kiểm tra cấu hình đủ điều kiện |
| `UpdateManifest.cs` | DTO `latest.json` + **canonical payload** dùng để ký/verify |
| `UpdateSignatureVerifier.cs` | Verify ECDSA P-256 / SHA-256 (IEEE P1363) |
| `UpdateManifestValidator.cs` | Kiểm tra schema, build id, SHA-256, size, scheme/host của package URL, chữ ký |
| `UpdateManifestClient.cs` | Tải + deserialize + validate manifest |
| `UpdatePackageInstaller.cs` | Tải gói (progress), kiểm tra size + SHA-256, gọi extractor, sinh apply script, chạy PowerShell |
| `UpdatePackageExtractor.cs` | Giải nén **chỉ** các file trong allow-list, chặn zip-slip |
| `UpdatePackagePaths.cs` | Chuẩn hoá/validate đường dẫn entry |
| `UpdateApplyScript.cs` | Template PowerShell: chờ process thoát → backup → copy → restart → rollback khi lỗi → xoá staging |
| `UpdateHousekeeping.cs` | Dọn rác cập nhật lúc khởi động: `%TEMP%\TNBot-update-*` (>1 ngày) và `.tnbot-update-backup-*` (>7 ngày) |
| `UpdatePreference.cs` | Lưu build id người dùng đã “bỏ qua” (`User/BotUpdatePreference.json`) |
| `UpdatePromptDialog.cs` | Hộp thoại “Update now / Later / Skip this build” (dựng bằng code, không Designer) |
| `UpdateProgressDialog.cs` | Hộp thoại tải + verify + stage (dựng bằng code) |
| `AutoUpdater.cs` | Điểm vào: `RunStartupCheck()` |

### Luồng chạy (kênh `signedManifest`)

```
Program.Main
  └─ Application.SetHighDpiMode(...)
  └─ UpdateHousekeeping.Cleanup()            ← xoá staging/backup cũ (không đụng mục mới)
  └─ AutoUpdater.RunStartupCheck()          ← chỉ chạy khi source = signedManifest
       ├─ BotUpdateSettings.Current          (User/BotUpdate.json)
       ├─ UpdateManifestClient.TryGetManifest
       │    └─ UpdateManifestValidator.TryValidate  (schema/build/hash/size/host/signature)
       ├─ UpdatePreference.IsSkipped ?  → tiếp tục khởi động
       ├─ UpdatePromptDialog → Later / Skip / UpdateNow
       ├─ UpdateProgressDialog
       │    └─ UpdatePackageInstaller.ApplyAsync
       │         ├─ download → size check
       │         ├─ SHA-256 check
       │         ├─ UpdatePackageExtractor.Extract (allow-list + zip-slip)
       │         ├─ write apply-update.ps1
       │         └─ start powershell.exe -File apply-update.ps1 ...
       └─ return false  → Program.Main return → process thoát
                         → script chờ process thoát, backup, copy, restart
```

Kênh `github` chạy muộn hơn, trong `Main_Load`, và **chỉ** khi `source = "github"`.

---

## 2. `User/BotUpdate.json`

File được **tự tạo** ở lần chạy đầu tiên (nếu chưa có), nội dung mặc định:

```jsonc
{
  // "off" | "github" | "signedManifest"
  "source": "off",

  "feedUrl": "",          // URL tuyệt đối của latest.json (https, hoặc http loopback để test)
  "publicKey": "",        // Base64 SubjectPublicKeyInfo (ECDSA P-256)
  "currentBuildId": "",   // build id của EXE đang chạy
  "allowedHosts": [],     // host phụ được phép tải gói (host của feed luôn được phép)
  "packageFiles": [ "TNBot.exe", "TNBot.Updater.exe" ],
  "restartExecutable": "TNBot.exe",
  "timeoutSeconds": 20,
  "gitHubReleaseApi": ""  // kênh github: endpoint release API; rỗng = mặc định built-in
}
```

Ghi chú:

- File JSON cho phép **comment** (`//`) và dấu phẩy cuối.
- `source = signedManifest` chỉ chạy khi **đủ** `feedUrl` + `publicKey` + `currentBuildId` + `packageFiles`.
- `currentBuildId` phải trùng một phần tử trong `eligibleBuildIds` của manifest thì bản mới được mời cập nhật.
- `packageFiles` là **allow-list tuyệt đối**: gói zip phải chứa **đúng** danh sách này (thiếu/thừa đều bị từ chối).
- `UpdatePreference` lưu `SkippedBuildId`; bấm “Skip this build” sẽ không hỏi lại build đó.

---

## 3. Định dạng `latest.json`

```json
{
  "schemaVersion": 1,
  "targetBuildId": "TNBot-2.11.0",
  "displayVersion": "2.11.0",
  "packageUrl": "packages/TNBot-2.11.0.zip",
  "packageSha256": "3f0c...64 hex...",
  "packageSize": 1234567,
  "eligibleBuildIds": ["TNBot-2.10.0", "TNBot-2.10.1"],
  "notes": ["Dòng 1", "Dòng 2"],
  "signature": "Base64 ECDSA P-256 (IEEE P1363)"
}
```

Chỉ `schemaVersion = 1` được hỗ trợ. `packageUrl` có thể tương đối so với URL của manifest.

### Canonical payload được ký

8 dòng, nối bằng **LF** (`\n`, không phải CRLF):

```
schemaVersion
Base64(targetBuildId)
Base64(displayVersion)
Base64(packageUrl)
SHA256(packageUrl-content) viết HOA
packageSize
Base64(eligibleBuildIds nối bằng LF)
Base64(notes nối bằng LF)
```

Base64 là Base64 chuẩn của UTF-8 (không phải Base64Url). Đây đúng là payload mà bản Update gốc dùng,
nên `UpdateManifest.BuildSigningPayload()` port 1:1.

---

## 4. Ký manifest & phát hành

### 4.1 Tạo khoá + ký

```powershell
powershell -ExecutionPolicy Bypass -File "TNBot\tools\Sign-UpdateManifest.ps1" `
  -ManifestPath latest.json `
  -KeyPath update-key.json `
  -PublicKeyPath update-key.pub `
  -OutputPath latest.signed.json `
  -NewKey
```

Script in ra:

- `latest.signed.json` — manifest đã có `signature`
- `update-key.pub` — giá trị Base64 để dán vào `"publicKey"`
- canonical payload + signature (để đối chiếu)

Lần ký sau **bỏ `-NewKey`** và trỏ `-KeyPath` tới file khoá đã tạo.

- Khoá lưu dạng JSON `{ curve, x, y, d }` (Base64) → chạy được cả **Windows PowerShell 5.1** và PowerShell 7.
- Public key xuất ra là **SPKI DER** chuẩn cho P-256 (`MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE...`).
- **Không** commit `update-key.json`; chỉ public key nằm trong cấu hình client.

### 4.2 Bố trí server

Bất kỳ static hosting HTTPS nào:

```
https://updates.example.com/tnbot/latest.json
https://updates.example.com/tnbot/packages/TNBot-2.11.0.zip
```

`User/BotUpdate.json`:

```json
{
  "source": "signedManifest",
  "feedUrl": "https://updates.example.com/tnbot/latest.json",
  "publicKey": "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE...",
  "currentBuildId": "TNBot-2.10.0",
  "packageFiles": [ "TNBot.exe", "TNBot.Updater.exe" ],
  "restartExecutable": "TNBot.exe"
}
```

Package zip **chỉ** chứa các file trong `packageFiles`, đường dẫn tương đối từ thư mục cài
(ví dụ `TNBot.exe`, `TNBot.Updater.exe`). Không có thư mục thừa, không `../`, không ổ đĩa.

### 4.3 Quy trình phát hành

1. Build Release, nén **đúng** danh sách file trong `packageFiles` thành zip.
2. Tính SHA-256 (hex) + kích thước byte của zip.
3. Tạo `latest.json` với `targetBuildId` mới và `eligibleBuildIds` = các build được phép nâng cấp.
4. Ký bằng script → `latest.signed.json`.
5. Upload zip + manifest (đặt tên `latest.json` trên server).
6. Tăng `currentBuildId` trong `User/BotUpdate.json` tương ứng từng bản build phát hành.

---

## 5. Cơ chế thay file (apply script)

Sinh tại `%TEMP%\TNBot-update-<guid>\apply-update.ps1`, chạy ẩn bằng `powershell.exe`:

1. Chờ process TNBot thoát (tối đa 60 giây, poll 500 ms).
2. Backup các file sắp thay vào `<install>\.tnbot-update-backup-<TargetBuildId>`.
3. Copy file từ stage vào thư mục cài (tạo thư mục con nếu cần).
4. Ghi log `<install>\User\Logs\Update\apply-update.log` và `Start-Process <restartExecutable>`.
5. Nếu bất kỳ bước nào lỗi: **phục hồi backup**, khởi động lại bản cũ, hiện MessageBox lỗi.
6. `finally`: xoá stage **và** cả thư mục temp của lần cập nhật (zip + script + log tạm).

> **Dọn dẹp:** backup được giữ lại để rollback thủ công; `UpdateHousekeeping` xoá backup cũ hơn
> **7 ngày** và staging cũ hơn **1 ngày** ở mỗi lần khởi động. Nhờ vậy một lần update lỗi giữa
> chừng vẫn còn dấu vết để điều tra, còn rác lâu ngày thì tự biến mất.

Đã kiểm thử thực tế (xem mục 7): thay file thành công, rollback khi thiếu file, restart, log,
xoá staging sau khi apply.

---

## 6. Kênh GitHub (legacy)

- `Application/TNBot/Views/Updater.cs` giữ nguyên hành vi cũ (release API → tải zip → `update_temp\update.zip`).
- Đã sửa trong Phase 5:
  - `_latestReleaseApi` đọc từ `gitHubReleaseApi` (nếu có) thay vì hard-code.
  - Khi bấm Update: gọi `TNBot.Updater.exe --wait <pid> --restart <exe>` thay vì chạy không tham số.
  - `Main_Load` chỉ tạo `Updater` khi `source = "github"` và dispose đúng cách khi không có bản mới.
- `Application/TNBot.Updater/Program.cs` đã viết lại:
  - `--wait <pid>`: chờ process thoát (tối đa 60 s) thay vì kill theo tên.
  - `--restart <exe>`: mặc định `TNBot.exe` (trước đây hard-code tên file cũ).
  - Giải nén vào `update_temp\stage` rồi copy đệ quy, xoá `update_temp` sau khi xong.
  - `InstallPath` lấy từ `AppContext.BaseDirectory` (không phụ thuộc CWD).

> Lưu ý: repo release mặc định vẫn là `myildirimofficial/RSBot` (kế thừa bản gốc). Khi có repo
> TNBot, đặt `gitHubReleaseApi` trong `User/BotUpdate.json`.

---

## 7. Đã kiểm chứng (harness tạm, không nằm trong solution)

| Hạng mục | Kết quả |
|---|---|
| Canonical payload đúng 8 dòng, đúng thứ tự/format | ✅ |
| Ký + verify ECDSA P-256 (IEEE P1363) | ✅ |
| Sửa nội dung sau khi ký → bị từ chối | ✅ |
| Khoá khác → bị từ chối | ✅ |
| Thiếu `signature` → bị từ chối | ✅ |
| Validator: build không eligible / http thường / host lạ / schema lạ | ✅ bị từ chối |
| Validator: host trong `allowedHosts` | ✅ chấp nhận |
| Extractor: đúng allow-list | ✅ giải nén |
| Extractor: file ngoài allow-list / thiếu file / `../` | ✅ từ chối, không ghi ra ngoài |
| Apply script: cú pháp PowerShell | ✅ 0 parse error |
| Apply script: copy + backup + restart + log | ✅ |
| Apply script: rollback khi thiếu file | ✅ phục hồi bản cũ |
| `tools/Sign-UpdateManifest.ps1` (PowerShell 5.1) ký → C# verify | ✅ |
| Ký lại bằng key đã lưu (không `-NewKey`) | ✅ |
| Sửa `packageSize` trong file đã ký → verify fail | ✅ |

### Phase 7 — kiểm chứng thêm

| Hạng mục | Kết quả |
|---|---|
| E2E loopback: prompt → tải → verify → apply → backup → thay file → restart | ✅ (Phase 6) |
| Log apply nằm tại `<install>\User\Logs\Update\apply-update.log` | ✅ |
| Thư mục `%TEMP%\TNBot-update-*` bị xoá sau khi apply | ✅ (E2E assert) |
| Housekeeping lúc khởi động: xoá staging cũ >1 ngày, giữ staging mới | ✅ (smoke test) |
| Housekeeping: xoá backup cũ >7 ngày, giữ backup mới | ✅ (smoke test) |

---

## 8. Xử lý sự cố

| Hiện tượng | Nguyên nhân thường gặp |
|---|---|
| Không có prompt cập nhật | `source` ≠ `signedManifest`, thiếu `feedUrl`/`publicKey`/`currentBuildId`, hoặc manifest không eligible với build hiện tại |
| “signature is invalid” | Sai canonical payload (CRLF thay vì LF, SHA không viết HOA, key khác), hoặc sửa JSON sau khi ký |
| “package size does not match” | `packageSize` không đúng byte của zip |
| “file that is not allowed” | Zip có file ngoài `packageFiles` (kể cả file rác của OS như `Thumbs.db`) |
| “missing required files” | Zip thiếu file trong `packageFiles` |
| Update tải xong nhưng không thay file | Xem `<install>\User\Logs\Update\apply-update.log`; kiểm tra quyền ghi thư mục cài |
| Bị hỏi lại bản đã skip | Xoá `User/BotUpdatePreference.json` hoặc đổi build id |

---

## 9. Chưa chốt / việc tiếp theo

1. **Server phát hành**: chưa có → `source` mặc định `off`. Khi có: điền `feedUrl`, `publicKey`,
   `currentBuildId` và phát hành zip + manifest theo mục 4.
2. **Build id**: hiện lấy từ cấu hình (`currentBuildId`). Có thể tự động hoá bằng
   `InformationalVersion` của assembly khi có pipeline build.
3. **Kiểm tra định kỳ**: hiện chỉ kiểm tra lúc khởi động (giống bản Update gốc).
4. **Đa ngôn ngữ**: dialog đang dùng tiếng Anh; có thể nối `LanguageManager` sau.
5. **Kênh GitHub**: cần repo thật + đổi `gitHubReleaseApi`.
6. **Chữ ký gói (không chỉ manifest)**: hiện bảo vệ bằng SHA-256 trong manifest đã ký (đủ mạnh);
   nếu muốn chống compromise server thì cần ký riêng từng package.
