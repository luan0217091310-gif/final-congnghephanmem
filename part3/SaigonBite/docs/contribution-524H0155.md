# Nguyễn Trọng Hiếu (524H0155) — UC3, UC5 và UC8

## Lessons Learnt

*Bản nháp do Codex hỗ trợ soạn từ kết quả chạy thử. Thành viên cần tự rà soát và diễn đạt trải nghiệm cá nhân trước khi nhóm đưa vào báo cáo cuối.*

Qua phần UC3, UC5 và UC8, em hiểu rõ hơn vì sao hai con số trên cùng một màn hình có thể phản ánh hai thời điểm khác nhau. Khi lọc R2 cho ngày 01/01/2000, District 1 có 0 đơn được xác nhận trong ngày đó nhưng vẫn hiển thị tải 10%. Số đơn xác nhận lấy từ lịch sử trong khoảng ngày đã chọn. Tải lấy số đơn đang ở trạng thái Confirmed hoặc Preparing chia cho sức chứa hiện tại của hub. Ví dụ này giúp em giải thích được từng con số khi trình bày báo cáo.

Em cũng rút ra rằng khi một ca kiểm thử thất bại, cần đọc lỗi để biết chương trình đã chạy đến bước nào. Ca kiểm thử hộ chiếu dừng ở bước khởi tạo cơ sở dữ liệu vì máy thiếu SQL Server LocalDB. Từ kết quả đó chưa thể kết luận quy tắc hộ chiếu đúng hay sai. Lần sau, em sẽ kiểm tra môi trường trước buổi demo và chạy riêng các ca kiểm thử đầu vào, chẳng hạn hộ chiếu ở hai biên 6 và 9 ký tự, để dễ xác định nguyên nhân.

## Khai báo sử dụng AI

Em sử dụng OpenAI Codex trong phần công việc liên quan đến UC3, UC5 và UC8. Codex đã đọc mã nguồn, viết và chạy 23 ca kiểm thử mới, phân tích lỗi khi chạy bộ kiểm thử toàn dự án, soạn kịch bản demo và tạo, đẩy 11 commit kiểm thử và tài liệu demo lên nhánh hieuhcod0904/uc3-uc5-uc8. Trên website demo, Codex đã chạy thử luồng xác thực khách du lịch, xem sức chứa hub và hàng đợi bếp, đồng thời đối chiếu báo cáo R2 với tệp CSV sau khi lọc ngày. Codex cũng hỗ trợ soạn bản nháp Lessons Learnt, viết khai báo này và đăng tài liệu lên GitHub.
