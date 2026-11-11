# ITEM MALL (F10) — VipRepairMall

Tính năng tự mua vật phẩm Item Mall (F10) cho nhân vật, port từ bản Update và viết lại sạch trong
Phase 7. Từ **2026-10-22** danh sách món **không còn hardcode**: bot đọc đúng Item Mall của client /
server đang dùng.

---

## 1. Thành phần

| Thành phần | Vị trí | Vai trò |
|---|---|---|
| `VipRepairMall` | `Library/FunSro.Core/Components/VipRepairMall.cs` | Đọc catalog F10, chọn món, gửi mua, verify phản hồi, dùng vé x2HH, tự dừng khi mất đồng bộ |
| `VipMallView` | `Plugins/FunSro.Items/Views/VipMallView.cs` | Tab **Item Mall** trong plugin Items: lọc theo tab, tìm kiếm, chọn món, số gói, đánh dấu vé x2HH |
| Tab đăng ký | `Plugins/FunSro.Items/Views/Main.cs` (`InitializeVipMallTab`) | Thêm tab "Item Mall" (dựng bằng code, không sửa Designer) |
| Hook/Handler | `Network/Hooks/.../BuyItemHook.cs`, `Inventory/MallPurchaseHook.cs`, `Network/Handler/Agent/MallPurchaseResponse.cs`, `InventoryOperationResponse.cs` | Chặn mua thủ công khi đang tự mua; viết lại phản hồi mua thành pick-up |
| Sử dụng khác | `LoopBundle` (bùa phản hồi), `Ability` (chuyển đồ pet), `Player.GetCurrentAmmunitionType` | Tránh xung đột túi đồ |

---

## 2. Catalog lấy từ đâu (theo từng server)

F10 (tab, món, vị trí slot) do **client dựng từ dữ liệu tham chiếu của chính client đó**; server chỉ
xác thực `(group, shop, tab, slot)` khi mua. Vì vậy nguồn đúng và duy nhất cho bot là `media.pk2`
của client tương ứng — thứ `ReferenceManager` đã nạp sẵn:

```
RefShopGroup (GROUP_MALL) → RefMappingShopGroup → RefShop
   → RefMappingShopWithTab → RefShopTab → RefShopGoods (tab, PACKAGE_*, slot)
   → RefScrapOfPackageItem (package → ITEM_*, Data = số lượng/gói)
   → RefPackageItem (package → ID dùng cho packet 0x7034)
   → ItemData (tên, icon, TypeID, MaxStack, ReqLevel)
```

`VipRepairMall.LoadProducts()`:

1. tìm shop group `GROUP_MALL` (fallback: group có mọi shop tên `MALL_*`);
2. duyệt shop → tab → goods, map package → item;
3. **chỉ giữ món tiêu hao** (`TypeID2 == 3`) vì luồng mua/pick-up hiện tại chỉ xử lý được món xếp chồng
   (avatar/trang bị/pet vẫn nằm trong F10 nhưng không đưa vào danh sách tự mua);
4. bỏ qua package trùng (mua ở slot đầu tiên), package thiếu dữ liệu tham chiếu;
5. số lượng mỗi gói = `RefScrapOfPackageItem.Data`; nếu client ghi `0` (vé, pet, booth, đá alchemy…)
   thì coi là **1**;
6. `PackageItemId` lấy từ `RefPackageItem.txt` (hỗ trợ cả 2 layout: file index split của iSRO và
   file dữ liệu trực tiếp của private server).

Kết quả trên client test (`E:\Sro Lac Viet 30.08`, client type `Vietnam`, `GROUP_MALL` id 1051):

| Hạng mục | Giá trị |
|---|---|
| Tổng món F10 | **201** (5 shop, 21 tab) |
| Món tiêu hao (đưa vào bot) | **75**, 0 unavailable, 10 nhóm tab |
| Còn lại | 110 avatar/trang bị + 16 pet (không hỗ trợ tự mua) |

> Ghi chú lịch sử: trước 2026-10-22 bot dùng danh sách cứng 12 mã + 2 mã vé trong
> `ManagedProductCodes`/`PremiumCodes` (kế thừa từ bản Update). Trên client Lac Viet danh sách này
> chỉ hiện **12 dòng**, thiếu 190 món, và hiện `ITEM_MALL_RESURRECTION_60P_SCROLL` dù server không bán.

---

## 3. Vé Thượng hạng (x2HH)

Mã vé khác nhau theo server (`ITEM_MALL_PREMIUM_GOLDTIME`, `..._GLOBAL_GOLDTIME_PLUS`,
`ITEM_MALL_GOLD_TIME_SERVICE_TICKET_4W`, …) nên **không hardcode**. Người dùng đánh dấu 1 món trong
tab Item Mall (cột **Vé x2HH**); bot lưu `FunSro.Items.VipMall.PremiumPackage` và:

- mỗi đợt chỉ mua **1 gói** cho món đó;
- dùng vé trước khi mua (packet `0x704C`), sau đó chờ buff `SKILL_MALL_PRE_APRU_4W_01` / skill id `5412`
  trong 15 giây;
- nếu không thấy buff → dừng mua và khoá dùng vé tới lần đăng nhập sau.

Chỉ món có `MaxStack == 1` mới bật được ô đánh dấu (vé/thẻ dùng một lần).

---

## 4. Giao thức packet

### 4.1 Mua (client → server): opcode `0x7034`, sub-op `24`

```
byte  24                      // Item Mall purchase
ushort shopGroupId
byte   shopIndex
byte   tabIndex
byte   slotIndex
string packageCode            // ASCII (codepage 20127), lấy từ RefShopGoods
ushort 1                      // số lượng gói mỗi lần gửi
ulong  0
uint   packageItemId          // ID lấy từ bảng RefPackageItem
```

`VipRepairMall.PurchasePayload(product)` dựng payload này từ dữ liệu thật của catalog
(`ShopGroupId`, `ShopIndex`, `TabIndex`, `SlotIndex`, `PackageCode`, `PackageItemId`).

> **Cần xác nhận trong game:** trường `uint` cuối packet. Nếu server từ chối giao dịch, đây là chỗ
> kiểm tra đầu tiên (hiện vẫn giữ `RefPackageItem.ID` như bản Update).

### 4.2 Phản hồi (server → client), cùng opcode `0x7034`

```
[0]    = 1                 // success
[1]    = 24
[2..3] = shopGroupId
[4]    = shopIndex
[5]    = tabIndex
[6]    = slotIndex
[7]    = 1
[8]    = destination slot  // 13 <= slot < inventory capacity
[9..10]= 1                 // ushort
[11..14]= 0                // uint
```

Sau khi verify, phản hồi được **viết lại** thành packet pick-up `0xB034`:
`1, SP_PICK_ITEM, slot, [int 0 nếu client > Thailand], itemId(uint), bundleSize(ushort)`.
Nếu phản hồi không đúng layout → dừng mua và yêu cầu đăng nhập lại.

### 4.3 Vé x2HH (dùng vật phẩm): opcode `0x704C`

```
byte slot
int/ushort tid              // int nếu client > Vietnam, ngược lại ushort
```

---

## 5. Cấu hình (PlayerConfig)

Lưu trong `User/<profile>/<nhân vật>.rs`:

| Key | Kiểu | Ý nghĩa |
|---|---|---|
| `FunSro.Items.VipMall.<PackageCode>.Selected` | bool | Món được chọn để tự mua (khóa theo **package code** của F10) |
| `FunSro.Items.VipMall.<PackageCode>.Packages` | int 1–10 | Số gói mỗi đợt |
| `FunSro.Items.VipMall.PremiumPackage` | string | Package code của vé Thượng hạng do người dùng đánh dấu |
| `FunSro.Items.VipMall.PremiumUnconfirmed` | bool | Đang chờ xác nhận đã dùng vé x2HH |
| `FunSro.Items.VipMall.PremiumPurchaseUnconfirmed` | bool | Đang chờ xác nhận đã mua vé x2HH |

**Migration:** bản cũ lưu lựa chọn theo item code (`FunSro.Items.VipMall.ITEM_MALL_*.Selected`).
`IsSelected`/`GetSelectedPackages` đọc key mới trước, nếu chưa có thì đọc key cũ → lựa chọn cũ vẫn
được giữ; lần đổi tiếp theo sẽ ghi key mới.

---

## 6. Luồng hoạt động

```
OnLoadGameData → VipRepairMall.LoadProducts (catalog theo client) → CatalogVersion++
VipMallView (timer 700ms) thấy CatalogVersion đổi → rebuild danh sách trên UI thread
OnEnterGame / OnAgentServerDisconnected → ResetSession
OnStartBot → RestoreSelections → Arm(selections)
OnTick (mỗi tick):
  ├─ nếu buff Thượng hạng đã có → xác nhận, mở khoá
  ├─ nếu đang chờ vé x2HH quá 15 s → stop
  ├─ nếu đang chờ mua quá 15 s → abort (yêu cầu relogin)
  └─ nếu đang Armed và bot chạy:
       ├─ bỏ qua khi chết / đang teleport / shopping / pickup / pet transfer / sort / exchange / cooldown
       ├─ dùng vé x2HH nếu có trong túi và queue có vé
       ├─ chọn món kế tiếp (bỏ món đã có, không đủ điều kiện, hoặc đạn đã có trong pet)
       ├─ kiểm tra ô túi trống >= số gói
       └─ gửi mua 1 gói → chờ phản hồi → pick-up → lặp
```

Điều kiện dừng tự động: vật phẩm không còn phù hợp (cấp/chủng tộc), không đủ ô túi, giao dịch lỗi
hoặc quá hạn, mất đồng bộ túi đồ, người dùng mua F10 thủ công, đổi phiên.

Điều kiện mua: `ReqLevel1 <= level` nhân vật; đạn: `TypeID4 == 1` chỉ Trung Hoa, `TypeID4 == 2` chỉ
Châu Âu (thay cho hardcode mã `ITEM_MALL_QUIVER`/`ITEM_MALL_BOLT` trước đây).

---

## 7. UI

Tab **Item Mall** nằm trong plugin **Items**:

- Thanh lọc: chọn **Tab** (nhóm tab của F10), ô **Tìm** (theo tên/mã), số món hiển thị.
- Bảng: Chọn · icon · Tên · Tab · Số gói · Đang có · Vé x2HH.
- **Bật tự mua** (xác nhận danh sách trước khi bật; áp dụng cả món đang bị ẩn bởi bộ lọc),
  **Dừng**, **Tải lại F10**.
- Nhãn trạng thái = `VipRepairMall.Status`, cập nhật mỗi 700 ms.
- Dựng hoàn toàn bằng code (`VipMallView`), không sửa `.Designer.cs` / `.resx`.
- Danh sách được dựng lại trên **UI thread** khi catalog đổi (game data nạp ở thread nền).

---

## 8. Kiểm chứng (2026-10-22)

| Hạng mục | Kết quả |
|---|---|
| Build `build.ps1 -Configuration Release -DoNotStart` | ✅ **0 error / 0 warning** |
| Catalog trên Lac Viet (`E:\Sro Lac Viet 30.08`) | ✅ **75 món, 0 unavailable**, 10 nhóm tab |
| `PurchasePayload` mẫu | ✅ đúng layout `24, groupId, shop, tab, slot, "PACKAGE_…", 1, 0, id` |
| Khởi động bot (Debug tắt) | ✅ cửa sổ `FunSro`, không lỗi |
| Mở F10 trong game, mua thật | ⏳ **người dùng kiểm tra** |

Ghi chú: bản Release tắt log mức Debug (`Kernel.Debug`); muốn xem log chi tiết `[ItemMall]` thì bật
`FunSro.DebugEnvironment{true}` trong profile.

---

## 9. Việc còn lại

1. **Test trong game** (ưu tiên): mở F10 đối chiếu danh sách, chọn 1 món rẻ (búa sửa đồ) → Bật tự mua,
   kiểm tra packet được nhận, pick-up thành công, số lượng trong túi tăng; đánh dấu vé x2HH và thử dùng.
2. Nếu server trả layout phản hồi khác cho client khác (VTC/Lac Viet), mở rộng
   `IsMatchingPurchaseResponse`/`RewritePurchaseForClient` theo `Game.ClientType`.
3. Giá silk **không có trong dữ liệu client** (`RefShopGoods` không có cột giá). Muốn hiển thị giá cần
   bảng giá xuất từ DB server (`Data/ItemMall/<server>.json` — phương án B đã ghi trong
   `_scratch/ITEMMALL_FINDINGS.md`).
4. Hỗ trợ tự mua avatar/trang bị/pet (cần xử lý pick-up/equip khác) — hiện chỉ hiển thị/không hỗ trợ.
