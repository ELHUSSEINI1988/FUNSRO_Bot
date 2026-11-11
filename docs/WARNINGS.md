# WARNINGS — FunSro

Tình trạng warning của toàn solution sau Phase 7, cách kiểm tra và kế hoạch xử lý phần còn lại.

---

## 1. Tổng quan

| Thời điểm | Debug | Release | Ghi chú |
|---|---|---|---|
| Cuối Phase 6 (baseline) | **297** | 297 | có cả warning "thật" (CS0649/CS0169/CS0414/CS0162...) |
| Cuối Phase 7 | **220** | **220** | **0 warning "thật"**, chỉ còn nullable flow của code upstream |

- Build: `tools/Build-All.ps1 -Configuration Debug,Release -Rebuild` → **46/46 project OK, 0 error**.
- 220 warning là **duy nhất theo project** (Build-All đã de-duplicate; MSBuild in lặp rất nhiều lần).

### Phân bố 220 warning

| Project | Số warning | Loại | Nguồn |
|---|---:|---|---|
| `SDUI` | 113 | CS8618/8625/8603/8600/8602/8601/8604/8622/8605 | code UI gốc (upstream) |
| `FunSro.NavMeshApi` | 103 | như trên | code navmesh gốc (upstream) |
| `FunSro.FileSystem` | 4 | CS8618/8603 | code pk2 gốc (upstream) |
| Còn lại (19 project) | **0** | — | — |

### Phân bố theo mã

| Mã | Số lượng | Ý nghĩa |
|---|---:|---|
| CS8618 | 64 | field/property non-nullable chưa khởi tạo trong ctor |
| CS8625 | 41 | gán `null` cho non-nullable |
| CS8603 | 30 | `return` có thể null |
| CS8600 | 28 | gán null/possible-null cho non-nullable |
| CS8602 | 23 | dereference possible-null |
| CS8601 | 12 | gán possible-null |
| CS8622 | 8 | delegate nullability không khớp |
| CS8604 | 8 | argument possible-null |
| CS8605 | 6 | unbox possible-null |

---

## 2. Đã dọn trong Phase 7 (77 warning)

| Mã | Số lượng | Cách sửa |
|---|---:|---|
| CS0649 | 15 | `VipRepairMall` viết lại: bỏ `Class300–306`, các field delegate cache của decompiler |
| CS8632 | 22 | thêm `#nullable enable annotations` cho 13 file dùng `?` trong project nullable-disabled |
| CS0169 | 12 | bỏ field chết: `VipRepairMall.Product` backing-field rác, `TopBorderStayTicks`, `radioStand`, `groupBox`, `label2`, `numMountMinHP`, `label20`, `checkUseMountHP`, `_didFirstDraw` |
| CS0414 | 6 | bỏ `_mouseState` (Button/Radio/Toggle), `_isActive`, `IsStayAtTopBorder`, `_isApplyingTheme` — chỉ gán, không đọc |
| CS0612 | 4 | `SkillInfo.Isbugged` → `IsBugged` (bỏ `[Obsolete]`, sửa chính tả + doc) |
| CS0219 | 3 | bỏ local không dùng (`raycastCount`, 2 hằng `LVS_EX_*`) |
| CS0162 | 2 | `Kernel.Debug` viết lại `#if/#else`; `VipRepairMall` bỏ nhánh `if (!true)` |
| CS0168 | 2 | bỏ biến catch không dùng (`Client.cs`, `Quest/Views/Main.cs`) |
| CS0472 | 1 | `InventoryItem.OptLevel`: so sánh `uint` với `null` → bỏ |
| CS0108 | 1 | `ModernRegionInfo.Load` thêm `new` |
| CS0067 | 1 | `ValueProvider.OnAnimationProgress`: pragma + comment (giữ API) |
| CS8765 / CS8767 | 6 | thêm `[AllowNull]` cho override `Text`; `Compare(object? x, object? y)`; `Equals(object? obj)` |
| **Tổng** | **77** | 297 − 77 = 220 |

Ngoài ra đã bỏ 6 field chết trong `.Designer.cs` (Training/Inventory/Protection) sau khi được
người dùng xác nhận — chỉ xoá khai báo field, không đổi layout.

---

## 3. Vì sao 220 warning còn lại được để sang Phase 8

- Toàn bộ nằm trong **code gốc upstream** (`SDUI`, `FunSro.NavMeshApi`, `FunSro.FileSystem`) —
  các project bật `<Nullable>enable</Nullable>` nhưng code viết trước khi có nullable.
- Không ảnh hưởng build/runtime; rủi ro sửa cao hơn nhiều so với giá trị (phần lớn là `?.`,
  `= null!`, annotation nullability ở UI control).
- Phase 6 đã chốt "nullable để sau"; Phase 7 ưu tiên warning "thật" (CS0649/0169/0414/0162...).

### Kế hoạch đề xuất cho Phase 8

1. Làm theo **từng file**, bắt đầu từ file ít warning:
   - `FunSro.FileSystem` (4) → `PackReader` dùng `= null!` cho field khởi tạo trong `Read`,
     `Blowfish` trả `null` được khai báo `byte[]?`.
   - `NavMeshApi` (103): chủ yếu `NavMeshTerrain.cs`, `NavMeshManager.cs`, `NavMeshObj.cs`;
     thêm `?`/`!`/guard theo flow, không đổi thuật toán.
   - `SDUI` (113): `UIWindow.cs`, `MultiPageControl.cs`, `AnimationManager.cs`; dùng
     `= null!` cho control tạo trong `InitializeComponent`, `[AllowNull]` cho property override.
2. Sau mỗi file: `dotnet build <project> -c Debug` + chạy `Test-Smoke` (UI có thể vỡ nếu sửa sai).
3. Mục tiêu: **0 warning** cả Debug và Release; ghi lại số liệu vào file này.
4. Không dùng `<NoWarn>` hay tắt nullable toàn project — sẽ che mất lỗi thật về sau.

---

## 4. Cách kiểm tra

```powershell
cd "E:\DeepSeek\Sro Bot\FunSro"

# Build lại toàn bộ và lấy số warning chính xác (phải dùng -Rebuild,
# build incremental sẽ báo 0 warning vì không compile lại)
powershell -NoProfile -ExecutionPolicy Bypass -Command "& '.\tools\Build-All.ps1' -Configuration Debug,Release -Rebuild"

# Log chi tiết từng project
Get-ChildItem tools\build-logs\Debug\*.log
```

- `tools/Build-All.ps1` chỉ đếm warning **thuộc project đang build** và **de-duplicate**.
- Warning của project được tham chiếu không bị tính lặp cho project hiện tại.

---

## 5. Ghi chú

- `FunSro.exe` (app chính): **0 warning** từ Phase 6.
- `FunSro.Core`: **0 warning** sau khi `VipRepairMall` được viết lại.
- Warning nullable **không** xuất hiện trong 19 project còn lại vì các project đó
  `<Nullable>disable</Nullable>`.
