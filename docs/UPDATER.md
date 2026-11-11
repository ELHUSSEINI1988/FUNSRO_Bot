# TỰ ĐỘNG CẬP NHẬT — FunSro

Cơ chế cập nhật đọc một tệp JSON nhỏ (`latest-<edition>.json`) từ GitHub Releases, so phiên bản, hỏi
người dùng, tải gói mới, kiểm tra SHA-256 rồi thay đúng một thứ: **launcher** (bản 1 tệp) hoặc
**`App\<id>\`** (bản thư mục). Cấu hình người dùng trong `Instances\` không bao giờ bị chạm.

---

## 1. Kênh phát hành

Mỗi release trên GitHub chứa **cả hai edition** cùng một tag `v<version>`:

| Asset | Dùng cho |
|---|---|
| `FunSro-full-<version>.exe` | bản 1 tệp, edition Full |
| `FunSro-lite-<version>.exe` | bản 1 tệp, edition Lite |
| `FunSro-full-<version>-app.zip` | bản thư mục (portable), Full |
| `FunSro-lite-<version>-app.zip` | bản thư mục (portable), Lite |
| `latest-full.json` / `latest-lite.json` | manifest cho updater |
| `SHA256SUMS-full.txt` / `SHA256SUMS-lite.txt` | checksum để kiểm tra tay |

Manifest được lấy từ URL ổn định, **không gọi GitHub API** nên không bị giới hạn 60 request/giờ:

```
https://github.com/<owner>/<repo>/releases/latest/download/latest-<edition>.json
```

`<owner>/<repo>` nằm trong `UpdateChannel` (`Library/FunSro.Core/Update/UpdateChannel.cs`); bản này để
`ncthi33/FunSro` nhưng `DefaultFeedUrl` đang trống vì cập nhật mạng bị tắt cho fork cục bộ. Đổi ở đó
nếu phát hành thật, hoặc ghi đè bằng `update\settings.json`.

---

## 2. Manifest

```json
{
  "schema": 1,
  "version": "2.11.0",
  "edition": "full",
  "publishedAt": "2026-10-25T06:11:20Z",
  "notes": ["Sửa lỗi ...", "Thêm ..."],
  "single":   { "url": "FunSro-full-2.11.0.exe",     "sha256": "…", "size": 68455424 },
  "portable": { "url": "FunSro-full-2.11.0-app.zip", "sha256": "…", "size": 68374638 }
}
```

- `url` có thể **tương đối** — được resolve theo URL của manifest, nên chỉ cần tên tệp.
- `edition` phải khớp bản đang chạy; Lite sẽ **từ chối** manifest của Full và ngược lại.
- `size` và `sha256` là bắt buộc; sai một trong hai là hủy cài.
- Script đóng gói sinh manifest tự động (`tools\Build-SingleExe.ps1`), không sửa tay.

---

## 3. Luồng cập nhật

```
Khởi động (sau khi cửa sổ chính hiện)      Menu Tools → Check for updates
        │                                           │
        └──────────────► UpdateService.FindUpdateAsync ◄───┘
                          │  GET latest-<edition>.json
                          │  so Version với AssemblyInformationalVersion
                          ▼
                    có bản mới?
                     │        │
                    không    có ──► (im lặng nếu tự động; báo "up to date" nếu bấm menu)
                              ▼
                 UpdatePromptDialog: phiên bản, ghi chú, dung lượng
                 [Update now] [Later] [Skip this version]
                              ▼
                 UpdateDownloadDialog: tải vào <home>\update\ + progress
                              ▼
                 kiểm tra size + SHA-256 (+ edition)
                              ▼
        ┌─────────────────────┴─────────────────────┐
   bản 1 tệp                                  bản thư mục
   backup <home>\FunSro.exe                    giải nén App\<id mới>\
   thay bằng exe mới                          ghi marker .payload
        └─────────────────────┬─────────────────────┘
                              ▼
                 Process.Start(<home>\FunSro.exe) + Application.Exit()
                 launcher bung payload mới / chọn App mới nhất
```

- **Tự động kiểm tra**: 1 lần sau khi cửa sổ chính hiện, chạy nền, lỗi mạng bị bỏ qua (chỉ ghi log
  mức Warning). Tắt bằng `"checkOnStartup": false`.
- **Kiểm tra tay**: menu **Tools → Check for updates**, luôn báo kết quả.
- **Skip this version**: lưu vào `update\settings.json`, không hỏi lại đúng phiên bản đó.

---

## 4. Cấu hình

`<home>\update\settings.json` (dùng chung mọi instance, không nằm trong profile nhân vật):

```json
{
  "feedUrl": "",
  "checkOnStartup": true,
  "skippedVersion": ""
}
```

| Khóa | Ý nghĩa |
|---|---|
| `feedUrl` | Rỗng = dùng kênh mặc định của build. Đặt URL tuyệt đối để trỏ feed khác (test, mirror, repo riêng) |
| `checkOnStartup` | `false` = không tự kiểm tra khi khởi động (vẫn kiểm tra tay được) |
| `skippedVersion` | Phiên bản người dùng đã chọn "Skip" |

Tệp được tạo tự động ở lần chạy đầu. Xóa tệp để trở về mặc định.

---

## 5. Cách áp dụng

### Bản một tệp (`FunSro.exe` ~65 MB)

1. Tải `FunSro-<edition>-<version>.exe` vào `<home>\update\`.
2. Kiểm tra size + SHA-256.
3. Sao lưu launcher hiện tại vào `<home>\update\backup\FunSro-<version-cũ>.exe`.
4. Ghi đè `<home>\FunSro.exe` (thử lại 5 lần nếu tệp đang bận); nếu lỗi thì phục hồi từ backup.
5. Khởi động lại launcher; launcher bung `App\<id mới>` và xóa `App\` cũ.

### Bản thư mục (`App\<id>\`)

1. Tải `FunSro-<edition>-<version>-app.zip`.
2. Giải nén vào `App\<8 ký tự đầu SHA-256>\` qua thư mục staging rồi `Directory.Move`.
3. Ghi marker `.payload` = id.
4. Khởi động lại launcher nhỏ; launcher chọn `App\` mới nhất và dọn bản cũ.

`Instances\` (profile, autologin, cấu hình nhân vật, log) **không bị thay đổi** trong cả hai trường hợp.

---

## 6. Bảo mật

- Bắt buộc **HTTPS** (ngoại lệ duy nhất: HTTP loopback, dùng cho test).
- Mọi gói phải khớp **SHA-256** và **size** ghi trong manifest; sai thì không cài.
- Bản hiện tại **chưa ký manifest** (phương án U1). Rủi ro: nếu repo GitHub bị chiếm, kẻ tấn công có
  thể phát hành gói độc. Nâng cấp lên chữ ký ECDSA P-256 (U2) là việc của phase sau: ký
  `latest-<edition>.json` trong CI, nhúng public key vào build.
- Không còn updater nội bộ kiểu cũ; chỉ một cơ chế sửa tệp duy nhất.

---

## 7. Phát hành một phiên bản

1. Sửa `version.json` (ví dụ `2.11.0`) trong một PR, cập nhật release notes nếu có.
2. Merge vào `main`.
3. Tạo tag khớp version và push:

```powershell
git tag v2.11.0
git push origin v2.11.0
```

4. `.github/workflows/release.yml` sẽ: kiểm tra tag == `version.json` → build + đóng gói **Full** và
   **Lite** → tạo một GitHub Release với 8 asset ở mục 1.

Tag lệch `version.json` sẽ **fail** ngay, tránh phát hành sai phiên bản.

---

## 8. Kiểm thử

```powershell
powershell -ExecutionPolicy Bypass -File tools\phase8\Test-UpdateFlow.ps1
```

Script dựng một HTTP feed cục bộ (manifest + gói giả) và chạy `InstanceProbe update` (cùng
`UpdateService` với app) để kiểm tra 22 điểm:

- đọc manifest, so phiên bản, báo có bản mới;
- tải + verify, thay launcher bản 1 tệp, tạo backup;
- giải nén `App\<id>` cho bản portable, marker đúng;
- edition sai bị từ chối;
- SHA-256 sai không được chạm vào launcher;
- feed thiếu → lỗi rõ ràng;
- `Instances\` không bị đụng.

---

## 9. Gỡ lỗi

| Hiện tượng | Nguyên nhân / cách xử lý |
|---|---|
| Không thấy hộp thoại cập nhật | `checkOnStartup` false, đã "Skip" phiên bản đó, hoặc build đã mới nhất. Bấm menu Tools → Check for updates để kiểm tra tay |
| Log `[Update] The update check failed: … 404` | Repo/tag chưa có asset `latest-<edition>.json`, hoặc `UpdateChannel` trỏ sai repo |
| `The manifest is for the 'full' edition` | Đang chạy Lite nhưng feed trả manifest Full (hoặc `feedUrl` bị đặt sai) |
| `The downloaded package failed the SHA-256 check` | Gói tải lỗi/asset bị thay; thử lại, kiểm tra `SHA256SUMS-*.txt` |
| `Could not replace …FunSro.exe` | Launcher đang bị khóa (AV/Explorer); backup nằm ở `update\backup\` |
| Muốn quay lại bản cũ | Thay `FunSro.exe` bằng tệp trong `update\backup\`, hoặc tải lại bản cũ từ Releases |
