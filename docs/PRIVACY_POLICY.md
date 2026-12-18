# FluentInk Privacy Policy / Chính sách quyền riêng tư

**Effective Date / Ngày hiệu lực:** 2026-12-14  
**Version / Phiên bản:** 4.0.0

---

## English (Microsoft Store Summary)

FluentInk is designed with an **offline-first, privacy-by-default** architecture. The developer does **not** operate cloud servers, analytics, advertising SDKs, or telemetry pipelines that collect your personal notes, drawings, audio, or usage behavior.

### 1. Local Data Storage
- Notebooks (`.fink`), PDF annotation projects, recovery checkpoints, thumbnails, settings (`settings.json`), and diagnostic crash/lifecycle logs are stored **locally on your device** under `%LocalAppData%\FluentInk` or folders you explicitly select.
- Password/PIN-protected `.fink` documents are encrypted locally on-device using **AES-GCM** and Argon2id key derivation. Your password/PIN is never transmitted anywhere.

### 2. Device Permissions & Why They Are Used
- **Microphone (`microphone`):** Used **only when you explicitly start Audio Sync Recording**. Audio is recorded locally into a WAV track and optionally embedded inside your own `.fink` notebook. FluentInk never listens in the background.
- **Camera (`webcam`):** Used **only when you explicitly choose Insert → Camera** via Windows Camera Capture UI. Captured photos are inserted solely into your active local notebook.
- **Internet Access (`internetClient`):** Used **only when you trigger one of two optional actions**:
  1. **Offline Vietnamese Handwriting OCR Model Download:** Downloads model weights from Hugging Face over HTTPS with strict SHA-256 checksum verification (`VietnameseModelManager`).
  2. **Bring-Your-Own-Key (BYOK) AI Teaching Assistant (Optional):** When you enter your own API key (stored locally using Windows DPAPI encryption) and send a prompt in AI Chat, only the content you choose to include is sent directly from your device to the AI provider you configured (e.g., OpenAI, Anthropic, Google Gemini, Groq, OpenRouter, or custom endpoint), governed by that provider's own privacy policy.

### 3. Microsoft Store Purchases
- In-app purchases (`fluentink-premium`) and license restoration are processed directly by **Microsoft Store** via `Windows.Services.Store`. FluentInk never receives or stores your payment card details.

### 4. Contact & Support
- For privacy inquiries, bug reports, or support, please use the support/contact listing on our Microsoft Store product page or open `%LocalAppData%\FluentInk\logs` via **Settings → Help & About → Open Logs Folder**.

---

## Tiếng Việt

FluentInk được xây dựng theo kiến trúc **ưu tiên ngoại tuyến (offline-first)** và bảo vệ quyền riêng tư mặc định. Nhà phát triển **không** vận hành máy chủ theo dõi, không nhúng quảng cáo và không thu thập dữ liệu sử dụng cá nhân.

### 1. Lưu trữ cục bộ trên thiết bị
- Toàn bộ sổ tay (`.fink`), dự án PDF, bản nháp phục hồi, cài đặt (`settings.json`) và log chẩn đoán lỗi đều được lưu **trực tiếp trên máy của bạn** tại `%LocalAppData%\FluentInk` hoặc thư mục bạn chọn.
- Tài liệu đặt mật khẩu/PIN được mã hóa cục bộ bằng **AES-GCM**; mật khẩu không bao giờ bị gửi ra ngoài.

### 2. Quyền thiết bị & Internet
- **Micro:** Chỉ kích hoạt **khi bạn chủ động bấm Ghi âm đồng bộ bài giảng (Audio Sync)**. Tệp âm thanh chỉ lưu cục bộ / nhúng trong file `.fink` của bạn.
- **Camera:** Chỉ kích hoạt **khi bạn chủ động chọn Chèn → Chụp từ Camera** thông qua giao diện Windows Camera. Ảnh chỉ chèn vào sổ tay cục bộ hiện tại.
- **Kết nối Internet:** Chỉ sử dụng trong 2 tác vụ tùy chọn do chính bạn bấm:
  1. Tải gói nhận dạng chữ viết tay tiếng Việt VietOCR từ Hugging Face qua HTTPS (có kiểm tra mã băm SHA-256).
  2. Tính năng **Trợ giảng AI (BYOK)** khi bạn tự cấu hình API Key riêng (Key được mã hóa cục bộ bằng Windows DPAPI) và gửi câu hỏi trực tiếp từ máy bạn tới nhà cung cấp AI bạn đã chọn.

### 3. Thanh toán qua Microsoft Store
- Mọi giao dịch nâng cấp gói **FluentInk Premium** (`fluentink-premium`) và khôi phục giao dịch đều do **Microsoft Store** xử lý thông qua API chính thức `Windows.Services.Store`; ứng dụng không thu thập thông tin thẻ thanh toán.
