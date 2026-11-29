# SaigonBite Design System v2

Prototype nguồn: `Prototype/Demo.html`. Plugin `Prototype/Figma/manifest.json` tự tạo đầy đủ các style và component dưới đây trong trang **0 · Design System** của Figma.

## Cập nhật prototype trong Figma

Trong Figma Desktop, mở file SaigonBite có quyền chỉnh sửa và import manifest `Figma_v3/manifest.json` qua **Plugins → Development → Import plugin from manifest**. Chạy **SaigonBite · Update design and prototype**. Plugin cập nhật trang **2 · Prototype** của file v3, giữ các frame trùng khớp và thêm các màn nghiệp vụ còn thiếu. Trong file trống, plugin dựng cả ba trang.

Mở **2 · Prototype → Present**. Màn **Choose a demo** dẫn tới đặt đơn, quản trị, bếp, shipper, mobile, dark mode và **Requirements map**. Trong màn chọn địa chỉ, **Quick picks** minh họa các trường hợp trong và ngoài vùng giao. Bản HTML hỗ trợ tìm kiếm tự do và kéo ghim. Thanh toán và mã xác minh trên Figma dùng dữ liệu mô phỏng.

## 1. Lưới (Bootstrap 5)
| Thiết bị | Cột | Lề | Gutter | Container |
|---|---|---|---|---|
| Desktop 1440 | 12 | 72 | 24 | `container-xl` 1320 |
| Tablet 768 | 8 (Bootstrap `md`) | 24 | 24 | `container-xl` |
| Mobile 375 | 4 | 16 | 16 | full width |

## 2. Khoảng cách và bo góc
- Spacing (thang 4px): 4, 8, 12, 16, 24, 32, 48, 64, 96
- Bo góc: 6 (chip nhỏ, thumbnail), 10 (button, input), 16 (card, modal)
- Bóng đổ: `Shadow/sm` 0 1 2 α.06 · `Shadow/md` 0 4 12 α.08 · `Shadow/lg` 0 16 40 α.14

## 3. Typography: Be Vietnam Pro
| Style | Size / line | Weight | Dùng cho |
|---|---|---|---|
| Display | 48/56 | 700 | Số lớn (tổng tiền PayPal) |
| H1 | 36/44 | 700 | Tiêu đề trang khách |
| H2 | 28/36 | 700 | Tiêu đề trang admin, tên hub |
| H3 | 22/30 | 600 | Tiêu đề section |
| Body | 16/24 | 400 / 500 | Nội dung |
| Small | 14/20 | 400 | Bảng, mô tả |
| Caption | 12/16 | 500 | Badge, nhãn cột |

## 4. Màu
| Nhóm | Mã HEX | Dùng cho |
|---|---|---|
| Primary 50 / 100 / 200 | #FFF7ED / #FFEDD5 / #FED7AA | Nền tab đang chọn, focus ring |
| Primary 500 | #EA580C | Viền input khi focus |
| **Primary 600** | **#C2410C** | Nút chính, link, số lượng giỏ hàng (tương phản 5,2:1 với nền trắng) |
| Primary 700 | #9A3412 | Hover nút chính |
| Accent 50 / 600 / 700 | #ECFDF5 / #059669 / #047857 | Ưu đãi Bếp vắng, trạng thái thành công |
| Neutral 0–900 | #FFFFFF … #1C1917 (stone) | Nền, chữ, viền |
| Success / Warning / Error / Info | #059669 / #B45309 / #DC2626 / #2563EB | Badge, thông báo, lỗi form |

Chữ thân dùng Neutral 800 (#292524) trên nền trắng, độ tương phản trên 4,5:1 (WCAG AA).

### Dark theme (v3)
| Token | Light | Dark |
|---|---|---|
| Surface (card, topbar) | #FFFFFF | #1B1917 |
| Background | #FAFAF9 | #121110 |
| Text chính | #1C1917 | #FBF8F5 |
| Viền | #E7E5E4 | #33302C |
| Nền nhạt Primary/Accent | #FFF7ED / #ECFDF5 | #2B1A10 / #0F2A21 |
Chữ trên nền nhạt chuyển sang màu sáng (#FDBA74, #6EE7B7, #FCA5A5) để giữ tương phản AA. Tile bản đồ được lọc tối.

## 5. Icon
Một bộ duy nhất là Lucide (nét 2px), cỡ 16, 20 và 24. Không dùng emoji, không dùng ảnh 3D hay ảnh do AI tạo. Ảnh món ăn là ảnh thật từ Wikimedia Commons, xem màn "Nguồn ảnh" trong prototype.

## 6. Component
| Component | Variants |
|---|---|
| Button | Type: Primary / Secondary / Ghost / Destructive × Size: SM 32 / MD 40 / LG 48 × State: Default / Hover / Disabled / Loading |
| Badge | Neutral / Success / Warning / Error / Info / Brand |
| Input | Default / Focus / Error / Disabled, có label và helper text |
| Prototype còn có | Card, chip, stepper số lượng, payment option, timeline, table có phân trang, tabs, modal, toast, empty state, meter (thanh tải bếp), switch |

## 7. Thay đổi so với bản Figma cũ (trước → sau)
| Màn | Trước | Sau |
|---|---|---|
| Toàn bộ | Khung SVG vẽ tay, chữ Arial, nhiều màu không theo hệ thống, không có lưới thật | Be Vietnam Pro, 1 màu chính + 1 màu nhấn, Bootstrap 5 thật, có responsive 375px |
| Thực đơn | Danh sách chữ, không có ảnh | Banner hub, thẻ món có ảnh thật, giỏ hàng cố định bên phải, banner Bếp vắng |
| Thanh toán | Một bảng dòng giá | Chia 3 bước (địa chỉ, thanh toán, voucher), thẻ phương thức có trạng thái chọn, bảng giá S/Q/V/D/R, trạng thái lỗi voucher |
| VNPay / PayPal | Một dòng "Simulated" | Trang cổng sandbox riêng có thẻ test và OTP; PayPal hiển thị tiền USD theo tỷ giá chốt |
| Theo dõi đơn | 3 dòng text | Timeline 6 bước, thẻ thanh toán, modal sửa món tính lại 277.000 ₫, modal huỷ có hoàn tiền |
| Admin | Cùng thanh menu với khách | Sidebar kiểu SaaS, dashboard KPI, tải bếp trực tiếp, biểu đồ đơn theo giờ, bảng có phân trang |
| UC2 / UC3 | Bảng 4 dòng | Bảng có ảnh, bộ lọc, modal sửa giá; form sức chứa có lỗi tại trường và xem trước tác động |
| R1 / R2 | 4 dòng số | KPI, biểu đồ thanh hai chiều, banner đối soát 0 ₫, bảng R2 có thanh tải và trường hợp N/A |
| Mới | Chưa có | Màn hình bếp (kanban), shipper COD (mobile), empty state bếp quá tải, khách du lịch tiếng Anh |
