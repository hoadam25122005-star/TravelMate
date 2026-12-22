# TravelMate

## Mở ứng dụng

Trên Windows x64, chạy **TravelMate.cmd** trong thư mục dự án hoặc giải nén **TravelMate-Windows-x64.zip** và chạy **TravelMate.cmd** trong thư mục đã giải nén. Mở [TravelMate](http://localhost:5080). Giữ cửa sổ máy chủ mở khi sử dụng. Nhấn Ctrl+C để dừng.

Chọn **Khám phá bản dùng thử** để tạo tài khoản ngẫu nhiên với ba hành trình mẫu. Mỗi lượt tạo một tài khoản khác. Đăng ký bằng email và mật khẩu riêng nếu muốn đăng nhập lại.

Dữ liệu nằm trong thư mục `data` của thư mục chạy máy chủ, mặc định là `bin/TravelMate-Windows/data` khi chạy bản đóng gói. Sao lưu cả thư mục khi máy chủ dừng. Không đưa dữ liệu và khóa ký lên kho mã nguồn. Có thể cấu hình đường dẫn riêng qua biến môi trường `TRAVEL_DATA`.

## Phạm vi sử dụng

- Ứng dụng dùng ASP.NET Core 10, Identity PasswordHasher, JWT 15 phút, refresh token xoay vòng, SQLite và JavaScript. Chạy một tiến trình máy chủ. Thời gian tính theo UTC+7. Mỗi chuyến tối đa 366 ngày.
- Tại Chia sẻ, nhập email và chọn quyền, sau đó gửi liên kết cho người nhận. Liên kết dùng một lần, hiệu lực 7 ngày, yêu cầu đăng nhập đúng tài khoản. Đổi quyền bằng cách nhập lại email. Máy chủ localhost chỉ truy cập được trên cùng máy. Có thể thử với hai hồ sơ trình duyệt.
- Địa điểm dùng danh mục mẫu, tọa độ tham khảo. Liên kết bản đồ cần Internet. Gợi ý chạy theo quy tắc. Tỷ giá minh họa 25.500 VND/USD và 28.000 VND/EUR. Chi phí được cộng theo VND. Báo cáo CSV có BOM UTF-8.
- Lần đầu cần kết nối để lưu ứng dụng. Ngoại tuyến cho phép đọc chuyến đã xem trên trình duyệt đó. Dữ liệu đồng bộ từ máy chủ khi kết nối lại. Các tệp đính kèm chỉ tải trực tuyến. Bản ngoại tuyến có thể vẫn đọc được đến lần đồng bộ sau khi quyền bị thu hồi.
- Nhắc nhở trong ứng dụng trước ngày đi và trong 60 phút trước hoạt động. Tiến trình nền kiểm tra mỗi 10 giây, giao diện cập nhật mỗi 30 giây. Không gửi thư.
- Bản này dành cho sử dụng cục bộ. Trước khi mở Internet cần cấu hình HTTPS, giới hạn tần suất, xác minh email, quản lý phiên và kiểm soát lưu trữ dữ liệu trên thiết bị. Token và bản lưu ngoại tuyến nằm trong localStorage. Đăng xuất khi dùng máy chung. Kiểm tra định dạng tải lên không thay thế quét mã độc.

## Phát triển và kiểm thử

Cài .NET SDK 10, Node 24 và Microsoft Edge. Chạy `npm ci`, `npm test`. Lệnh `npm start` chạy máy chủ từ mã nguồn. Bộ kiểm thử khởi động một máy chủ riêng trên cổng 5838 với SQLite trong thư mục tạm. Hai tệp kiểm thử là [tests.mjs](tests.mjs) và [browser.mjs](browser.mjs).

Đóng gói bằng `dotnet publish TravelMate.csproj -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=10.0.16 -c Release -o bin/TravelMate-Windows`. Sao chép TravelMate.cmd vào thư mục xuất. Trong PowerShell, đặt `$env:RELEASE=1` rồi chạy `node tests.mjs` để kiểm thử tệp thực thi.

## Các ca đã đạt trên bản Windows x64

| Mục | Nội dung kiểm thử |
| --- | --- |
| US-01 | Email sai, đăng ký, đăng nhập, phiên truy cập, từ chối dùng lại refresh token, đăng xuất |
| US-02 | Ghi và đọc lại hồ sơ |
| US-03 | Tạo chuyến, kiểm tra ngày và chủ sở hữu |
| US-04 | Phiên bản cũ, phân trang, lọc, sửa, xóa mềm |
| US-05 | Thêm hoạt động, từ chối giờ không hợp lệ |
| US-06 | Cập nhật thứ tự, từ chối số thứ tự trùng |
| US-07 | Trùng giờ và hai khoảng sát nhau |
| US-08 | Số ngày, sở thích ăn uống và nhịp độ |
| US-09 | Áp dụng danh sách, sửa từng gợi ý, thay ngày |
| US-10 | Tìm kiếm không dấu, lưu địa điểm và tọa độ |
| US-11 | Phân bổ hợp lệ và vượt tổng |
| US-12 | Số tiền dương, chi phí USD gắn với hoạt động |
| US-13 | Tính số dư, cảnh báo 80% và 100% |
| US-14 | Lưu và đánh dấu hành lý |
| US-15 | Liên kết sai, dùng lại, Viewer, Editor, thu hồi, đăng ký qua liên kết |
| US-16 | Từ chối nội dung sai, tải PDF và JPEG lên, liệt kê, xóa |
| US-17 | Nội dung CSV gồm lịch và tổng chi |
| US-18 | Nhắc khởi hành và giờ hoạt động |
| US-19 | Mất kết nối, tải lại trang, đọc lịch và kết nối lại |
| US-20 | Health check và ba chuyến mẫu. Audit ghi JSON ra console, chưa mô phỏng sự cố máy chủ |

Kiểm thử giao diện dùng Edge headless ở 1280×820 và 390×844. Xem [đăng nhập](login.png), [danh sách](home.png), [lịch trình di động](mobile.png).

## Nguồn giao diện

Bố cục tham khảo [shadcn/ui Blocks](https://ui.shadcn.com/blocks) và [Tabler](https://github.com/tabler/tabler). Mã giao diện viết riêng. Biểu tượng [Lucide](https://github.com/lucide-icons/lucide), phông [Manrope](https://fontsource.org/fonts/manrope) và giấy phép kèm trong wwwroot. Ảnh từ Unsplash gồm [Hạ Long](https://images.unsplash.com/photo-1528127269322-539801943592), [Cầu Vàng](https://images.unsplash.com/photo-1559592413-7cec4d0cae2b) và [hồ trên núi](https://images.unsplash.com/photo-1476514525535-07fb3b4ae5f1).
