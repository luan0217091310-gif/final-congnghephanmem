# Part 2 SaigonBite (Team G2, Tier 4): tình trạng bài nộp (v3)

## 1. Bài nộp chính (`Bai_nop/`, tiếng Anh)
| File | Nội dung |
|---|---|
| `TeamG2_Part2_Design.pdf` | 23 trang, 23 bookmark. Trang 12 bổ sung ERD lịch sử giá. Trang 19 và 23 mở bản Figma Present công khai. |
| `TeamG2_Part2_Presentation.pptx` | 15 slide, kịch bản 9 phút 15 giây, ghi chú tiếng Anh theo từng người |
| `readme.txt` | Liên kết Figma và GitHub, phân công use case, Tier 4 đề xuất |

## 2. Các phiên bản để so sánh
| Phiên bản | Vị trí |
|---|---|
| Web v3 (mới) | `Prototype/Demo_v3.html` + plugin Figma `Prototype/Figma_v3/manifest.json` |
| Web v2 (giữ nguyên) | `Prototype/Demo.html` + plugin `Prototype/Figma/manifest.json` |
| PDF và slide v2 (slide tiếng Việt) | `Ban_v2_tieng_Viet/` |
| Bản của AI trước đó | `_backup_truoc_Tier4/` |

## 3. Web v3 có gì mới so với v2
- **Bản đồ thật (Leaflet + OpenStreetMap)**:
  - Chọn địa chỉ bằng cách tìm kiếm, chạm vào bản đồ, kéo ghim hoặc dùng vị trí hiện tại.
  - Khoảng cách và phí giao cập nhật ngay. Địa chỉ vượt 8 km bị từ chối (BR2, BR3).
  - Đường giao và shipper di chuyển trên trang theo dõi đơn.
  - Bản đồ các bếp kèm vùng giao 8 km trên dashboard.
- **Engine tính giá chạy thật** theo BR1–BR14: giờ cao điểm, mưa, tải bếp, voucher (GIAM20K, SAIGON50), miễn phí giao khi đơn từ 300.000 ₫, làm tròn một lần, giới hạn COD.
- **Giỏ hàng hoạt động thật**: thêm/bớt món, lọc theo danh mục, tìm kiếm; trạng thái được lưu lại khi tải lại trang.
- **Máy trạng thái đơn hàng**: demo có tám trạng thái. Nút mô phỏng đi theo luồng giao thành công. Huỷ và giao thất bại là hai nhánh kết thúc. Chuyển trạng thái sai bị từ chối, đơn chỉ sửa được khi Placed và giao COD cần xác nhận thu tiền (BR14–BR17).
- **Các màn admin liên thông với nhau**:
  - Lưu sức chứa mới thì ưu đãi trên thực đơn khách thay đổi ngay.
  - Đổi giá món thì giỏ mới dùng giá mới.
  - Công tắc mưa lớn ảnh hưởng tới báo giá mới.
- **Dark mode**: theo cài đặt hệ thống, có nút bật/tắt trên mọi màn.
- **Ctrl+K**: bảng lệnh để chuyển màn nhanh khi demo.
- **Nút "Demo"**: bảng điều khiển để chỉnh giờ, mưa, loại khách và bếp ngay khi thuyết trình.
- **Toast** thông báo; điều khiển được hoàn toàn bằng bàn phím; tôn trọng cài đặt giảm chuyển động.

Lần rà bản nộp đã chạy Playwright với 20 đối chiếu giá, luồng voucher, sửa đơn, hoàn tiền, COD, PayPal mô phỏng và lưu trạng thái khi tải lại. Cả 27 màn hình được kiểm tra ở chiều rộng 375 px. Bản thiết kế test ứng dụng và cổng sandbox thật thuộc Part 3.

## 4. Đối chiếu yêu cầu Part 2 (Spec mục 4 + thông báo nộp bài) và Tier 4
| Yêu cầu | Vị trí | Tình trạng |
|---|---|---|
| Use case tổng quát có tổng quát hoá actor | PDF tr.2 · slide 3 | Đạt |
| Đặc tả use case (actor, pre, main, alternate/exception, post, FR/BR) | PDF tr.3–5 | Đạt |
| Activity hoặc sequence cho mỗi use case + State diagram đơn hàng | PDF tr.6–9, sequence sandbox tr.17 · slide 10 | Đạt |
| CRC + class diagram/ERD có Strategy cho thanh toán | PDF tr.10–12 · slide 5, 7, 9 | Đạt |
| Kiến trúc MVC, SOLID → NFR, nơi đặt quy tắc giá | PDF tr.13–15 · slide 6 | Đạt |
| UI/UX: ảnh màn hình, lưới responsive, **link Figma công khai** | PDF tr.19–22 (link bấm được ở tr.19, 23) · slide 13, 15 · readme | Đạt — cần tự kiểm tra quyền xem ở cửa sổ ẩn danh |
| Thuyết trình 7–10 phút | 15 slide, kịch bản 9:55 gồm CRC, logic CSDL, hai loại khách và R1/R2 trên Figma | Cần diễn tập theo thời lượng |
| 1 PDF có bookmark; readme gồm Figma, GitHub, người sở hữu use case | `Bai_nop/` | Đủ tệp và liên kết |
| Tier 4 (a): sandbox thật VNPay/PayPal | PDF tr.11, 17 · slide 5, 14 · trang sandbox trong prototype | Đạt ở mức thiết kế |
| Tier 4 (b): Admin dashboard tương tác | PDF tr.16, 18, 21 · slide 12 · dashboard trong prototype | Đạt |
| Tier 4 (c): kế hoạch test tự động | PDF tr.15, 18 · slide 14 | Đạt ở mức thiết kế; code test thuộc Part 3 |
| Code First + Migrations | PDF tr.12–13 · slide 6 | Đạt |

## 5. Việc bạn cần làm
1. Mở liên kết trong cửa sổ ẩn danh và chạy luồng từ trang `2 · Prototype`. Trình duyệt kiểm tra nhận HTTP 403 nên quyền xem công khai chưa được xác nhận.
2. Xác nhận việc chuyển từ Tier 2 lên Tier 4 với giảng viên.
3. Nộp cùng phiên bản lên eLearning và Drive `part_2/` có quyền xem cho giảng viên.

## 6. Câu hỏi hội đồng có thể hỏi (trả lời bằng tiếng Anh)
1. **Why does editing a Placed order use the placement load, not the current load?** BR17: the order keeps a PriceSnapshot (time, load, rain, menu version). Using live values would change the customer's price just for editing quantity, and R1 could not be reproduced.
2. **Which classes change if the instructor adds a new payment method?** Only a new class that implements `IPaymentStrategy`, registered in PaymentSelector. OrderService and existing strategies are untouched (NFR2); the Git diff proves it.
3. **What if VNPay calls the IPN twice?** PaymentTransaction has a unique idempotency key. The second call is ignored, and the HMAC-SHA512 signature and amount are checked before recording.
4. **Does deactivating a dish delete data?** No. It is a soft delete (`Active = false`). OrderLine keeps name, category and sale price, so old orders and R1 stay correct (FR34).
5. **Which orders count toward the 90% limit?** Only Confirmed and Preparing. Placed does not use a slot. Exactly 90% blocks; exactly 30% gives no discount (BR7, BR8).
6. **PayPal cannot settle VND — how do you handle it?** The order total stays in VND. PayPalStrategy charges USD at a rate locked at checkout and stores amount, currency and rate on PaymentTransaction; refunds use the same rate (A-13).
7. **How is distance measured?** The prototype uses straight-line distance from the hub to the map pin, measured to 0.01 km (A-06). BR2 rejects orders beyond 8 km.
