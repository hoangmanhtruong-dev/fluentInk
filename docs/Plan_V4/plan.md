# FluentInk V4 — Kế hoạch Nâng cấp Hệ thống Menu `File`, Quản lý Phiên, Thư viện & Đồng bộ Dialog

> **Phạm vi Đợt 1:** Tập trung toàn diện vào nút **File**, toàn bộ 16 tác vụ bên trong, vá triệt để crash `Library` + lỗi UI dialog từ V3, xây dựng bộ chuyển đổi nhiều phiên sổ (`Workspace Session Switcher`), mở đa định dạng + kéo-thả (`Drag & Drop`), và chuẩn hóa `Export Hub` / `Version History` / `Protection`.  
> **Phạm vi Đợt tiếp theo:** Các công cụ vẽ và tác vụ trên thanh công cụ chính sẽ được người dùng phân tích bổ sung ở phần sau.

---

## 1. Tổng quan & Mục tiêu V4 (Đợt 1)

Qua kiểm tra thực tế giao diện và mã nguồn V3.1, phân hệ **File & Document Workflow** đang tồn tại 4 nhóm vấn đề lớn:

1. **Lỗi nghiêm trọng (`P0`):**
   - Bấm **`Library`** (`Ctrl+L`) gây đệ quy vô hạn (`StackOverflowException`) khiến app quay tròn rồi thoát ngay lập tức.
   - Dialog xác nhận từ V3 vẫn còn lỗi trộn ngôn ngữ Việt/Anh (`"Lưu sổ trước khi tạo mới?"` đi cùng nút `"Save    Ctrl+S"` và `"Back"`), nút chính bị màu tím mặc định của Windows thay vì **FluentInk Teal**, và đường kẻ ngang dưới tiêu đề không giãn hết 100% chiều rộng hộp thoại.
   - Bản nháp PDF > 14 trang ở bản Free khi khôi phục ghi nhầm log `ERR-UNEXPECTED`.
2. **Thiếu luồng đa phiên (`P1`):**
   - Tạo sổ mới (`Ctrl+N`) buộc phải lưu ra đĩa hoặc vứt bỏ toàn bộ nét vẽ hiện tại; chưa giữ tạm được 3–5 trang/sổ đang làm dở để chuyển qua lại nhanh trong một buổi dạy.
3. **Mở tệp còn hạn chế (`P2`):**
   - `Open…` (`Ctrl+O`) hiện chỉ tách rời `.fink` và `.pdf`, chưa có bộ lọc gộp `"Tất cả tệp hỗ trợ"`, chưa cho kéo-thả tệp trực tiếp vào bảng, và chưa hỗ trợ mở nhanh ảnh hay file `.txt`/`.md`.
4. **Menu `File` & hộp thoại phụ chưa tối ưu (`P3–P4`):**
   - Menu `File` dài 16 dòng toàn chữ trơn (thiếu icon, phím tắt chưa căn cột phải, thiếu submenu `Mở gần đây`), lại trộn cả công cụ vẽ (`Zoom Box`, `Layers`, `Templates`) vốn đã nằm ở thanh công cụ.
   - Thư viện (`Library`), Xuất tệp (`Export`), Lịch sử phiên bản (`Version History`), và Bảo mật (`Protection`) vẫn rời rạc.

---

## 2. Kiểm toán (Audit) Toàn Bộ 16 Tác Vụ Trong Menu `File` Hiện Tại

Nguồn đối chiếu: `ShowFileMenu` trong [Workspace.Controls.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Controls.cs#L536-L596).

| # | Mục hiện tại | Code hiện tại | Vấn đề tồn tại (UI/UX & Logic) | Hướng nâng cấp V4 |
|---|---|---|---|---|
| 1 | `New Notebook` (`Ctrl+N`) | `Workspace.NotebookPages.cs` → `NewNotebook()` | Buộc Lưu/Bỏ; mất nếu không lưu; popup hỏi trộn `"Save Ctrl+S"` / `"Back"` | Cho phép **Giữ tạm 3–5 sổ gần nhất**, nút pill chuyển nhanh + popup New Notebook hiện đại (chọn nền nhanh) |
| 2 | `Open Notebook or PDF…` (`Ctrl+O`) | `Workspace.Commands.cs` → `OpenFile()` | Tách `.fink` & `.pdf`; mở file mới đè/mất sổ nháp nếu chưa lưu; không kéo-thả | Bộ lọc gộp + **Drag & Drop**; mở ảnh/text/MD vào bảng; mở `.fink`/`.pdf` sang **Session mới** nếu bảng đang có nét |
| 3 | `Library…` (`Ctrl+L`) | `Workspace.Library.cs` → `ShowLibrary()` | **CRASH (`StackOverflowException`)**: `Fill()` cập nhật `folderFilter.ItemsSource` kích hoạt `SelectionChanged` vô hạn; List chữ trơn | Vá đệ quy + đổi sang **Filter Chips** + **Document Card** (badge loại, tag, nút nhanh) + Empty State |
| 4 | `Save` (`Ctrl+S`) | `Workspace.Commands.cs` → `SaveFile()` | Tiêu đề chỉ đổi nhẹ; nút `Menu.Save` gán lẫn phím tắt `"Lưu    Ctrl+S"` dùng chung cho nút trong dialog | Tách khóa text sạch & `KeyboardAcceleratorTextOverride`; thêm **chấm cam `●` báo chưa lưu** trên pill phiên |
| 5 | `Save As…` | `Workspace.Commands.cs` → `SaveFileAs()` | Chưa có phím tắt `Ctrl+Shift+S`; nhãn dài | Gắn `Ctrl+Shift+S`, icon Save As rõ ràng |
| 6 | `Version History…` | `Workspace.Library.cs` → `ShowVersionHistoryAsync()` | `ListBox` chỉ hiện mỗi chuỗi ngày giờ `ToString("G")`, thiếu dung lượng & mở sang phiên mới | Timeline Card có **thời gian tương đối** + **dung lượng (`KB/MB`)** + nút `"Mở ở phiên mới"` |
| 7 | `Export ▸` (5 mục con) | `Workspace.Png.cs`, `Workspace.NotebookPages.cs`, `Workspace.Pdf.cs`, `Workspace.PdfSummary.cs`, `Workspace.Frames.cs` | 5 đường rẽ tách biệt; riêng PNG có 2 bước popup + picker; thiếu tùy chọn scale `2×`/`3×` ở UI | Gom thành **Export Hub** (`Ctrl+E`) chọn định dạng + độ phân giải `1×/2×/3×` + xem trước kích thước |
| 8 | `PIN / Password Protection…` | `Workspace.Protection.cs` → `ProtectDocument()` | Không có thanh đo độ mạnh mật khẩu, không có nút hiện/ẩn ký tự | Thêm **Password Strength Meter**, nút mắt ẩn/hiện, kiểm tra khớp realtime |
| 9 | `Zoom Writing Box` | `Workspace.WritingZoom.cs` | Công cụ vẽ nằm lẫn trong menu `File` | Rút khỏi `File` (giữ ở thanh công cụ + menu `•••` + `Ctrl+Shift+W`) |
| 10 | `Ink Layers…` | `Workspace.Layers.cs` | Như trên | Rút khỏi `File` (giữ ở thanh công cụ + menu `•••` + `Ctrl+Shift+L`) |
| 11 | `Shape Templates…` | `Workspace.Templates.cs` | Như trên | Rút khỏi `File` (giữ ở nút `+` Chèn + `Ctrl+Shift+G`) |
| 12 | `Insert A4 Page` (PDF) | `Workspace.Pdf.cs` | Ẩn sâu trong menu `File` | Rút khỏi `File` (đã có trực tiếp trên thanh điều hướng PDF bên trái) |
| 13 | `Presentation Mode` (`F5`) | `Workspace.Presentation.cs` | Không có icon trong menu `File` | Giữ trong `File` (nhóm Trình chiếu) với icon `\uE786` + phím `F5` căn phải |
| 14 | `Pen Settings…` | `Workspace.PenButtons.cs` | Nằm rời rạc cuối `File` | Giữ nhóm Tùy chỉnh với icon `\uEDFB` (hoặc mở nhanh từ PenFlyout) |
| 15 | `Settings…` | `Workspace.Settings.cs` | Thiếu icon + phím tắt chuẩn `Ctrl+,` | Gắn icon `\uE713` + phím tắt `Ctrl+,` |
| 16 | `Onboarding & Tour…` & `Premium` & `Close PDF` | `Workspace.Onboarding.cs`, `Workspace.Premium.cs`, `Workspace.Pdf.cs` | Chữ trơn không icon, `Close PDF` lẫn cuối | Gom nhóm rõ ràng ở cuối menu `File`, đầy đủ icon đồng bộ & `Close Session/PDF` rõ ràng |

---

## 3. P0 — Vá Lỗi Nghiêm Trọng & Hoàn Thiện UI Dialog V3

### P0.1 Vá triệt để Crash `Library` (`StackOverflowException`)
- **Nguyên nhân gốc** tại [Workspace.Library.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Library.cs#L90-L103):
  - Line `221`: `folderFilter.SelectionChanged += (_, _) => Fill();`
  - Trong `Fill()`: line `99–101` gán lại `folderFilter.ItemsSource = ...` và `folderFilter.SelectedIndex = ...` → XAML bắn đồng bộ sự kiện `SelectionChanged` ngay trong khi `Fill()` đang chạy → gọi lại `Fill()` liên hoàn đến tràn stack (`StackOverflowException`, OS đóng tiến trình ngay).
- **Giải pháp:**
  1. Thêm biến guard `bool _fillingLibrary;` ở đầu `Fill()`: nếu `_fillingLibrary` đang `true` thì return ngay, bọc cập nhật bộ lọc trong `try { _fillingLibrary = true; ... } finally { _fillingLibrary = false; }`.
  2. Thay `ComboBox folderFilter` bằng hàng **Filter Chips ngang** (`Tất cả`, `Đã ghim`, `Sổ`, `PDF`, + từng tên thư mục người dùng) dùng `ToggleButton`/Chip — vừa hiện đại, 1 click lọc ngay, vừa không còn cơ chế mutating `ItemsSource` gây đệ quy.

### P0.2 Sửa trộn ngôn ngữ & phím tắt trong nút Dialog
- **Hiện trạng lỗi** (như ảnh user chụp ở dialog `NewNotebook`):
  - Chuỗi cứng tiếng Việt `"Lưu sổ trước khi tạo mới?"` trong [Workspace.NotebookPages.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.NotebookPages.cs#L218) và [Workspace.Commands.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Commands.cs#L474), [Workspace.Pdf.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Pdf.cs#L413).
  - Nút chính lấy `Loc.T("Menu.Save")` có giá trị `"Lưu    Ctrl+S"` (hoặc `"Save    Ctrl+S"`), khiến nút dialog hiện cả tổ hợp phím.
- **Giải pháp:**
  - Tách trong `Loc.cs`: mọi key `Menu.*` chỉ giữ tên tác vụ sạch (vd `"Lưu"` / `"Save"`), phím tắt đặt qua thuộc tính `KeyboardAcceleratorTextOverride` trên `MenuFlyoutItem`.
  - Đưa toàn bộ tiêu đề/nút của `NewNotebook`, `OpenNotebookFile`, `ConfirmClosePdf` vào `Loc.cs` đầy đủ cả **VI** và **EN**.

### P0.3 Sửa nút Primary màu tím & đường kẻ tiêu đề bị ngắn
- **Nguyên nhân gốc** tại [Workspace.Notices.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Notices.cs):
  - UWP `ContentDialog` mặc định dùng style `AccentButtonStyle` lấy `SystemAccentColor` của Windows (màu tím trên máy user), ghi đè `Setter(Background)` trong `Style` không đổi được VisualState `PointerOver`/`Pressed` hoặc bị WinUI theme dictionary lấn.
  - `Title` của `ContentDialog` bọc trong `ContentPresenter` không `HorizontalAlignment.Stretch` hết bề ngang hộp thoại nên đường kẻ `divider` trong `BuildDialogHeader` chỉ dài bằng chiều rộng dòng tiêu đề (ảnh 2).
- **Giải pháp:**
  1. Trong `StyleDialogColors(ContentDialog dialog)` ở [Workspace.Notices.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Notices.cs): ghi đè trực tiếp `dialog.Resources`:
     ```csharp
     dialog.Resources["AccentButtonBackground"] = Brush(Color.FromArgb(255, 0, 115, 104));
     dialog.Resources["AccentButtonBackgroundPointerOver"] = Brush(Color.FromArgb(255, 0, 137, 124));
     dialog.Resources["AccentButtonBackgroundPressed"] = Brush(Color.FromArgb(255, 0, 95, 86));
     dialog.Resources["AccentButtonForeground"] = Brush(Colors.White);
     dialog.Resources["AccentButtonForegroundPointerOver"] = Brush(Colors.White);
     dialog.Resources["AccentButtonForegroundPressed"] = Brush(Colors.White);
     dialog.Resources["ContentDialogTopOverlay"] = Brush(Colors.Transparent);
     ```
  2. Chuyển thanh `divider` 1px ra **đỉnh của phần `Content` (stretched full width)** hoặc bọc header vào container `HorizontalAlignment = HorizontalAlignment.Stretch` bên trong `ContentDialog.Content` / `TitleTemplate` để đường kẻ luôn kéo hết 100% chiều rộng dialog.

### P0.4 Xử lý mượt PDF > 14 trang khi khôi phục bản nháp
- Từ `crash-20261213-184518-746.log`, bản Free mở lại nháp PDF > 14 trang ném `InvalidOperationException` từ `EnsurePdfEntitlement` và bị `ShowError` xem như `ERR-UNEXPECTED`.
- **Giải pháp:** Bắt riêng `PdfLimitExceededException` (hoặc check trang trước khi nạp) trong `RecoverDraft` để hiện prompt `NoticeTone.Premium` mượt mà (`Mở khóa Premium` / `Bỏ bản nháp PDF này`) mà không ghi crash log lỗi hệ thống.

---

## 4. P1 — Multi-Workspace Session Switcher (Lưu Tạm & Chuyển 3–5 Sổ Gần Nhất)

```mermaid
flowchart LR
    Pill["Titlebar Pill Switcher (Tối đa 5 phiên)"] -->|"Click pill / Ctrl+Tab"| Mgr["SessionManager (Workspace.Sessions.cs)"]
    NewBtn["New Notebook Dialog"] -->|"Giữ tạm & Tạo sổ mới"| Mgr
    OpenBtn["Open File / Drag & Drop"] -->|"Mở tệp mới không mất bảng cũ"| Mgr
    Mgr <-->|"Save / Restore trạng thái tức thì"| Mem["Active WorkspaceState"]
    Mgr -->|"Checkpoint nền"| Disk["Drafts/sessions/slot-{id}.fink"]
```

### Kiến trúc lưu tạm nhiều phiên (`FluentInk.UI/Workspace.Sessions.cs` [NEW])
- **Giới hạn:** Tối đa **5 phiên đồng thời** (FIFO tự loại phiên cũ nhất đã sạch/đã lưu khi vượt 5, hoặc nhắc người dùng nếu cả 5 đều đang có thay đổi chưa lưu ra file).
- **Dữ liệu mỗi `WorkspaceSessionSlot`:**
  - `string Id`, `string DisplayName` (tên file hoặc `"Sổ tạm 1"`, `"Sổ tạm 2"`…), `string? FilePath`
  - `SessionKind Kind` (`Notebook` | `Pdf`)
  - Đối với Notebook: `List<NotebookPage> Pages`, `int PageIndex`, `PageFormat PageFormat`, `BoardColor BoardColor`, `Paper Paper`, `NotebookView View`, `IReadOnlyDictionary<string, byte[]> Assets`, `bool Dirty`, `FinkProtection? Protection`
  - Đối với PDF: giữ `NotebookSession` / `PdfSheet` hiện có và hỗ trợ 1 phiên PDF active + nhiều phiên Notebook tạm.
- **Lưu tạm xuống đĩa:**
  - Tự động ghi checkpoint theo từng `Id` vào `%LocalAppData%\FluentInk\Drafts\sessions\<id>.fink` (giữ nguyên toàn bộ cơ chế checkpoint chính `notebook.draft` để không ảnh hưởng `VerifyRecovery`).

### Giao diện chuyển nhanh trên thanh tiêu đề (`Workspace.Controls.cs`)
- Ngay bên phải logo + chữ **`FluentInk`** (`_grip`), đặt dãy tối đa **5 Session Pill nhỏ gọn** (tổng chiều rộng tối đa ~340 DIP, tự rút ngắn tên nếu nhiều pill hoặc thu gọn thành dropdown khi cửa sổ `< 820 DIP`):
  - **Pill đang mở:** nền nổi Teal nhạt, viền nhấn Teal.
  - **Chấm cam `●`:** hiện khi phiên đó có nét vẽ/thay đổi chưa lưu ra tệp `.fink`.
  - **Nút `×` nhỏ khi hover / trên pill:** đóng phiên (nếu có thay đổi chưa lưu → hỏi nhanh Lưu / Bỏ; nếu là phiên cuối cùng → chuyển về trang trắng sạch).
  - **Nút `+` nhỏ cuối dãy:** tạo nhanh sổ tạm mới tương đương `New Notebook`.
- **Phím tắt:** `Ctrl+Tab` / `Ctrl+Shift+Tab` chuyển vòng qua các phiên đang mở.

### Popup `New Notebook` hiện đại (`Workspace.NotebookPages.cs`)
Khi bấm `New Notebook` (`Ctrl+N`) lúc bảng hiện tại đang có nét/chưa lưu:
- Giao diện `FeatureDialog` Fluent 2 hiển thị:
  1. **Thẻ tóm tắt sổ đang mở:** tên sổ, số trang, số nét vẽ đang có.
  2. **Chọn nhanh kiểu bảng cho sổ mới** (chip gọn: `Bảng trắng`, `Bảng xanh phấn`, `Trang A4`, `Slide 16:9`).
  3. **3 nút hành động rõ nghĩa (đúng màu FluentInk Teal):**
     - Primary (Teal): **`Giữ tạm & Tạo sổ mới`** — cất sổ hiện tại vào Switcher trên thanh tiêu đề và mở sổ mới ngay lập tức, không mất gì.
     - Secondary: **`Lưu tệp & Tạo mới`** — mở `SaveFileDialog` lưu sổ cũ ra `.fink` rồi tạo sổ mới.
     - Close / Danger link nhỏ bên trong hoặc nút phụ: **`Bỏ thay đổi`** / **`Quay lại`**.

---

## 5. P2 — Nâng Cấp `Open…` Đa Định Dạng & Kéo-Thả (Drag & Drop)

Tạo `FluentInk.UI/Workspace.Import.cs` [NEW]:

### Định dạng hỗ trợ trong `Open…` (`Ctrl+O`)
Bộ lọc `OpenFileDialog` đặt mặc định lên đầu:
1. **`Tất cả tệp hỗ trợ`** (`*.fink;*.pdf;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.txt;*.md`)
2. `Sổ FluentInk (*.fink)`
3. `Tài liệu PDF (*.pdf)`
4. `Hình ảnh (*.png;*.jpg;*.jpeg;*.webp;*.bmp)`
5. `Văn bản & Markdown (*.txt;*.md)`

### Quy tắc xử lý theo định dạng
| Định dạng | Hành vi khi mở |
|---|---|
| `.fink` (Notebook hoặc PDF Project) | Nếu bảng hiện tại trống sạch → mở trực tiếp; nếu bảng hiện tại đang có nét/đối tượng → **tự giữ bảng cũ thành 1 phiên trên Session Switcher** rồi mở `.fink` ở phiên mới (chỉ hỏi khi đã đầy 5 phiên). |
| `.pdf` | Giữ nguyên bảo vệ 14 trang bản Free; nếu vượt 14 trang → hiện dialog `Premium` rõ ràng có nút mở trang nâng cấp. |
| `.png`, `.jpg`, `.jpeg`, `.webp`, `.bmp` | Đọc qua `CanvasAssetStore`, tự co vừa tối đa **70% vùng nhìn hiện tại**, chèn thành `CanvasObjectKind.Image` ở trung tâm bảng, tự chuyển sang công cụ `Lasso` để kéo/resize ngay, hiện Toast xanh `"Đã chèn ảnh vào bảng"`. |
| `.txt`, `.md` | Đọc UTF-8 an toàn (giới hạn `256 KB` để tránh lag UI), tạo `CanvasObjectKind.Text` ở trung tâm bảng với cỡ chữ hợp lý, hỗ trợ bấm Sửa ngay. |

### Kéo-Thả tệp vào cửa sổ app (`Drag & Drop`)
- Bật `window.AllowDrop = true` tại [Program.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Program.cs) và bắt `PreviewDragOver` / `PreviewDrop` (vì vùng vẽ nằm trong WPF `HwndHost` chứa XAML Islands, bắt sự kiện cấp `Window` đảm bảo nhận kéo-thả trên toàn bộ bề mặt cửa sổ).
- Khi người dùng kéo tệp hợp lệ vào cửa sổ: hiển thị lớp phủ mượt viền nét đứt màu Teal (`"Thả tệp để mở hoặc chèn vào bảng"`), thả chuột sẽ tự phân loại và xử lý đúng bảng quy tắc trên (hỗ trợ kéo nhiều ảnh cùng lúc).

---

## 6. P3 — Tái Cấu Trúc Menu `File` Chuẩn Win11 & Nâng Cấp `Library` Dạng Card

### Bố cục Menu `File` mới ([Workspace.Controls.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Controls.cs))
Mỗi `MenuFlyoutItem` dùng `Icon = new FontIcon { Glyph = ... }` (Segoe MDL2 Assets) và `KeyboardAcceleratorTextOverride`:

1. **Nhóm Tài liệu & Phiên:**
   - `Tạo sổ mới…` (`Ctrl+N`) — Icon `\uE8A5`
   - `Mở tệp…` (`Ctrl+O`) — Icon `\uE8E5`
   - `Mở gần đây ▸` (Submenu động tối đa 5 tệp gần nhất từ `LibraryStore`, phân biệt icon Sổ/PDF + mục `"Xóa danh sách gần đây"`) — Icon `\uE81C`
   - `Thư viện tài liệu…` (`Ctrl+L`) — Icon `\uE8F1`
2. **Nhóm Lưu & Xuất:**
   - `Lưu` (`Ctrl+S`) — Icon `\uE74E`
   - `Lưu thành…` (`Ctrl+Shift+S`) — Icon `\uE792`
   - `Lịch sử phiên bản…` — Icon `\uF738`
   - `Xuất tệp…` (`Ctrl+E`, mở Export Hub) — Icon `\uEDE1`
   - *(Vẫn giữ menu con `Xuất nhanh ▸` nếu cần bấm 1 click PNG/PDF)*
3. **Nhóm Bảo vệ & Trình chiếu:**
   - `Khóa PIN / Mật khẩu…` — Icon `\uE72E`
   - `Chế độ trình chiếu` (`F5`) — Icon `\uE786`
4. **Nhóm Thiết lập & Trợ giúp:**
   - `Cài đặt bút…` — Icon `\uEDFB`
   - `Cài đặt ứng dụng…` (`Ctrl+,`) — Icon `\uE713`
   - `Hướng dẫn & Tour` — Icon `\uE946`
   - `FluentInk Premium` — Icon `\uE735`
   - *(Khi đang mở PDF)* `Đóng tệp PDF` — Icon `\uE8BB`

*(Các công cụ thuần thao tác bảng như `Khung viết phóng to`, `Lớp mực`, `Hình mẫu`, `Chèn trang A4` nằm gọn trên thanh công cụ chính & nút `•••` để menu `File` sạch, đúng ngữ nghĩa.)*

### Giao diện `Library` mới ([Workspace.Library.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Library.cs))
- **Thanh tìm kiếm** ở trên cùng + nút **`Duyệt tệp…`**, **`Dọn tệp thiếu`**, **`Khôi phục nháp…`**.
- **Hàng Filter Chips ngang** (thay hoàn toàn `ComboBox` gây crash): `Tất cả`, `Đã ghim`, `Sổ`, `PDF`, và danh sách thư mục người dùng đã tạo.
- **Danh sách Document Cards:** Mỗi tệp là một `Border` bo góc `10px` gồm:
  - Badge màu phân biệt **`Sổ`** (Teal) / **`PDF`** (Crimson/Amber) / **`Khóa PIN`** (ổ khóa nhỏ nếu được mã hóa).
  - Tên tệp in đậm + đường dẫn thư mục rút gọn + mốc thời gian mở gần nhất (`"5 phút trước"`, `"Hôm qua"`…).
  - Chip hiển thị **Thư mục** và **Thẻ (Tags)** nếu có.
  - Hàng nút thao tác nhanh ngay trên Card được chọn: **`Mở`**, **`Ghim`**, **`Thư mục/Thẻ`**, **`Phiên bản`**, **`Gỡ`**.
- **Empty State trực quan:** Khi chưa có tệp nào hoặc bộ lọc không khớp, hiện icon + hướng dẫn ngắn + nút `Duyệt tệp…` / `Xóa bộ lọc`.

---

## 7. P4 — Export Hub, Version History Timeline, Trạng thái Lưu & Bảo mật PIN

1. **Export Hub (`FluentInk.UI/Workspace.ExportHub.cs` [NEW], phím `Ctrl+E`):**
   - Giao diện chọn 1 trong các chế độ bằng thẻ chọn trực quan: **Ảnh PNG**, **Sổ PDF**, **PDF đã chú thích** *(khi đang mở PDF)*, **Tóm tắt chú thích PDF** *(khi đang mở PDF)*, **Slide 16:9 PDF** *(khi có khung)*.
   - Khung tùy chọn tự đổi theo định dạng chọn:
     - Với **PNG**: vùng xuất (`Toàn vùng nhìn/Trang` vs `Vùng Lasso`), nền (`Trắng` vs `Trong suốt`), độ nét (`1× (96 DPI)` / `2× (192 DPI)` / `3× (288 DPI)`), và dòng **xem trước kích thước pixel dự kiến** (cảnh báo trước nếu vượt giới hạn `8192×8192` của `TileRenderer`).
     - Với **Notebook PDF**: nền bảng gốc hoặc nền trắng tiết kiệm mực khi in.
   - Khi xuất xong: hiện Toast xanh + nút **`Mở thư mục`**.

2. **Version History Timeline ([Workspace.Library.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Library.cs)):**
   - Thay danh sách chữ đơn điệu bằng các **Timeline Card** hiển thị: số thứ tự mốc, thời gian tương đối + ngày giờ chi tiết, dung lượng tệp (`KB` / `MB`), nút **`Mở ở phiên mới`** (nhanh để đối chiếu mà không ghi đè bản hiện tại) và **`Lưu thành bản sao…`**.

3. **Chỉ báo Trạng thái Lưu (`Dirty Indicator`):**
   - Pill phiên hiện tại và tiêu đề cửa sổ hiển thị chấm cam `●` tinh tế khi có thay đổi chưa lưu; mất ngay sau khi lưu xong (`Ctrl+S`) kèm Toast xanh `"Đã lưu"`.
   - Hỗ trợ phím tắt `Ctrl+Shift+S` cho `Save As`.

4. **Nâng cấp Hộp thoại Bảo mật PIN / Mật khẩu ([Workspace.Protection.cs](file:///d:/project_for_mtd/microsoft_app/fluentInk/FluentInk.UI/Workspace.Protection.cs)):**
   - Thêm thanh đo **Độ mạnh mật khẩu** (Yếu / Trung bình / Tốt dựa trên độ dài `>= 8..64` và độ đa dạng ký tự).
   - Cho phép bấm chuyển hiện/ẩn mật khẩu (`PasswordRevealMode`) để hạn chế gõ nhầm khi đặt mật khẩu dài.
   - Giữ nguyên chuẩn mã hóa AES-GCM `FINKPIN1` hiện có — tương thích 100% file cũ.

---

## 8. Danh Sách Tệp Thay Đổi, Ràng Buộc Tương Thích & Kế Hoạch Kiểm Thử

### Danh sách tệp dự kiến
- `[NEW]` `FluentInk.UI/Workspace.Sessions.cs` — quản lý tối đa 5 phiên sổ tạm + lưu checkpoint slot + phím tắt `Ctrl+Tab`
- `[NEW]` `FluentInk.UI/Workspace.Import.cs` — bộ lọc mở tệp đa định dạng + chèn Ảnh/Text/Markdown + xử lý Drag & Drop
- `[NEW]` `FluentInk.UI/Workspace.ExportHub.cs` — hộp thoại Export Hub hợp nhất (`1×/2×/3×`, ước lượng kích thước, Toast mở thư mục)
- `[MODIFY]` `FluentInk.UI/Workspace.Notices.cs` — override màu nút chính FluentInk Teal trong `ContentDialog.Resources`, sửa đường kẻ header full-width 100%
- `[MODIFY]` `FluentInk.UI/Workspace.Controls.cs` — Titlebar Session Switcher pills, tái cấu trúc `ShowFileMenu` có icon + phím tắt căn phải + submenu `Mở gần đây`
- `[MODIFY]` `FluentInk.UI/Workspace.Library.cs` — sửa triệt để `StackOverflowException` ở `Fill()`, Filter Chips + Document Cards + Timeline Version History
- `[MODIFY]` `FluentInk.UI/Workspace.NotebookPages.cs` — popup `NewNotebook` hiện đại với `"Giữ tạm & Tạo sổ mới"` + chọn nhanh nền bảng
- `[MODIFY]` `FluentInk.UI/Workspace.Commands.cs` — tách text nút sạch khỏi phím tắt, `Ctrl+Shift+S`, tích hợp `SessionManager` khi mở `.fink`/`.pdf`
- `[MODIFY]` `FluentInk.UI/Workspace.Pdf.cs`, `Workspace.Drafts.cs` — xử lý mượt PDF > 14 trang khi mở/khôi phục ở bản Free, bản địa hóa dialog `ConfirmClosePdf`
- `[MODIFY]` `FluentInk.UI/Workspace.Protection.cs` — thanh đo độ mạnh mật khẩu + nút hiện/ẩn mật khẩu
- `[MODIFY]` `FluentInk.UI/Program.cs` — bật `AllowDrop` & bắt `PreviewDragOver`/`PreviewDrop` ở cấp `Window`
- `[MODIFY]` `FluentInk.UI/Services/Loc.cs` — bổ sung đầy đủ 100% khóa **VI** và **EN** tương xứng
- `[MODIFY]` `tools/Verify/Program.cs` & `tools/VerifyStore/Program.cs` — bổ sung test tự động cho V4 (kiểm tra lọc Library không đệ quy, quản lý tối đa 5 phiên, import ảnh/text, `Loc` parity)

### Ràng buộc tương thích bắt buộc giữ nguyên (Invariants)
- **`tools/VerifyRecovery` Reflection Hooks:** Giữ nguyên các field/method nội bộ `_activeNotice`, `_document`, `_notebook`, `_pdf`, `_layerDialog`, `_searchDialog`, `_pinDialog`, `Write`, `OpenPdf`, `SavePdfProject`, `OpenNotebookFile`, `OpenPdfProjectWithProtection`, `OpenLibraryDocument`, `WritePng` (đảm bảo PNG trong suốt vẫn giữ alpha highlight `60%`).
- **`Workspace.Drafts.cs`:** Giữ nguyên `PrimaryButtonText = "Khôi phục"` trên dialog khôi phục bản nháp để `VerifyRecovery` tự động khớp và kiểm thử thành công.
- **`tools/VerifyStore`:** Toàn bộ key mới thêm vào `Loc.cs` phải khớp 100% giữa `Vi` và `En`.

### Thứ tự triển khai đề xuất (4 pha)
1. **Pha 1 (P0 + Vá Crash Library):** Sửa `StackOverflowException` trong `Library`, sửa màu nút Teal + full-width divider + tách ngôn ngữ `Loc.cs` trong `Notices`/`NotebookPages`/`Commands`/`Pdf`, xử lý mượt PDF > 14 trang khi recover.
2. **Pha 2 (P1 — Multi-Session Switcher):** Triển khai `Workspace.Sessions.cs`, pill chuyển phiên trên Titlebar, `Ctrl+Tab`, và popup `New Notebook` mới.
3. **Pha 3 (P2 — Multi-format Open & Drag & Drop):** Triển khai `Workspace.Import.cs`, bộ lọc gộp `OpenFileDialog`, mở/chèn Ảnh & Text/Markdown, và Drag & Drop cấp Window.
4. **Pha 4 (P3 + P4 — Menu `File`, Library Cards, Export Hub, History Timeline & Protection):** Hoàn thiện giao diện còn lại, viết test mới và kiểm thử toàn hệ thống.

### Kế hoạch Kiểm thử (Verification Plan)
1. **Build Release sạch:** `dotnet build FluentInk.sln -c Release` → `0 Warning(s), 0 Error(s)`.
2. **Chạy toàn bộ bộ test tự động:**
   - `dotnet run --project tools/Verify -c Release --no-build`
   - `dotnet run --project tools/VerifyStore -c Release --no-build`
   - `dotnet run --project tools/VerifyRecovery -c Release --no-build` (chế độ mặc định + 8 cờ `--lock`, `--pen`, `--png`, `--library`, `--writing`, `--profile`, `--gestures`, `--templates`).
3. **Kiểm tra thủ công trên app thật:**
   - Bấm **`Library`** (`Ctrl+L`) và chuyển qua lại các bộ lọc nhiều lần → mở tức thì, không quay tròn/crash.
   - Vẽ vài nét → bấm **`New Notebook` (`Ctrl+N`)** → kiểm tra dialog đúng màu Teal, đường kẻ dài 100%, đúng ngôn ngữ, bấm **`Giữ tạm & Tạo sổ mới`** và chuyển qua lại tối đa 5 phiên bằng pill / `Ctrl+Tab`.
   - Thử **`Open…` (`Ctrl+O`)** và **kéo-thả** file `.fink`, `.pdf`, `.png`, `.md` trực tiếp vào bảng.
   - Mở **`Export Hub` (`Ctrl+E`)**, xuất PNG `2×`, mở **`Version History`** và thử đặt mật khẩu với thanh đo độ mạnh.
