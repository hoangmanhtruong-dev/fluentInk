using System.Diagnostics;
using FluentInk.UI.Services;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private const string GeminiApiKeyStudioUrl = "https://aistudio.google.com/apikey";

    private sealed record AiTourStepSpec(
        string TitleKey,
        string FallbackTitle,
        string BodyKey,
        string FallbackBody,
        string TipKey,
        string FallbackTip,
        string Glyph
    );

    private Grid? _aiTourOverlay;
    private Border? _aiTourCard;
    private TextBlock? _aiTourBadge, _aiTourTitle, _aiTourBody, _aiTourTip, _aiTourFeedback;
    private FontIcon? _aiTourIcon;
    private StackPanel? _aiTourDots;
    private StackPanel? _aiTourActionHost;
    private Button? _aiTourBackBtn, _aiTourNextBtn;
    private int _aiTourStep;

    private bool IsAiTourOpen => _aiTourOverlay != null;

    private static AiTourStepSpec[] AiTourSteps() =>
    [
        new(
            "AiTour.S1Title",
            "Bước 1: API Key là gì? (Mô hình BYOK)",
            "AiTour.S1Body",
            "API Key giống như chiếc chìa khóa riêng nối FluentInk trực tiếp với nhà cung cấp AI (Gemini, OpenAI, Claude…). FluentInk chỉ lưu khóa trên máy bạn trong Windows Credential Locker — bạn tự kiểm soát chi phí và quyền riêng tư.",
            "AiTour.S1Tip",
            "Bạn cũng có thể dùng Ollama / LM Studio chạy 100% offline miễn phí không cần API key.",
            "\uE8D7"
        ),
        new(
            "AiTour.S2Title",
            "Bước 2: Chọn nhà cung cấp & Cảnh báo riêng tư Gemini",
            "AiTour.S2Body",
            "Người mới nên bắt đầu với Google Gemini (tạo key nhanh trong 1 phút). Tuy nhiên, theo Luật BVDLCN 91/2025 và điều khoản Gemini: với gói miễn phí, KHÔNG gửi họ tên học sinh, điểm số hay bài làm nhận diện cá nhân.",
            "AiTour.S2Tip",
            "FluentInk mặc định bật sẵn 'Xem trước dữ liệu trước khi gửi' và 'Che tên học sinh'.",
            "\uE7BA"
        ),
        new(
            "AiTour.S3Title",
            "Bước 3: Mở Google AI Studio để lấy API Key",
            "AiTour.S3Body",
            "Bấm nút bên dưới để mở aistudio.google.com/apikey trên trình duyệt, đăng nhập tài khoản Google (đủ 18 tuổi), chọn 'Create API key' rồi bấm Copy.",
            "AiTour.S3Tip",
            "Không chia sẻ ảnh chụp màn hình chứa API key khi đang livestream hay dạy Zoom.",
            "\uE774"
        ),
        new(
            "AiTour.S4Title",
            "Bước 4: Dán API Key (Ctrl+V) & Lưu an toàn",
            "AiTour.S4Body",
            "Dán API Key vừa sao chép vào ô bảo mật bên dưới (hoặc mở Cài đặt → API & Agent AI). Khóa sẽ được lưu mã hóa trong Windows Credential Locker và không bao giờ ghi vào tệp .fink.",
            "AiTour.S4Tip",
            "Dùng Ctrl+V để dán nguyên chuỗi, tránh thiếu ký tự đầu hoặc thừa khoảng trắng.",
            "\uE77F"
        ),
        new(
            "AiTour.S5Title",
            "Bước 5: Bấm Kiểm tra kết nối (Test Connection)",
            "AiTour.S5Body",
            "Bấm 'Kiểm tra kết nối' bên dưới. FluentInk chỉ gửi một yêu cầu ping siêu nhỏ (không đính kèm ghi chú của bạn) để xác nhận khóa hoạt động.",
            "AiTour.S5Tip",
            "Nếu báo lỗi, tour sẽ giữ nguyên ở bước này và hiển thị hướng dẫn khắc phục cụ thể.",
            "\uE9D9"
        ),
        new(
            "AiTour.S6Title",
            "Bước 6: Đặt hạn mức chi phí tháng",
            "AiTour.S6Body",
            "Chọn mức ngân sách hàng tháng phù hợp. FluentInk sẽ cảnh báo khi đạt 80% và tự động tạm dừng hỏi xác nhận ở mức 100% để bạn không bao giờ vượt chi phí ngoài ý muốn.",
            "AiTour.S6Tip",
            "Với nhu cầu soạn bài giảng hàng ngày, mức $2–$5/tháng trên Gemini Flash là rất dư dả.",
            "\uE8C7"
        ),
        new(
            "AiTour.S7Title",
            "Bước 7: Thử tạo 5 câu trắc nghiệm trong thanh Chat AI",
            "AiTour.S7Body",
            "Mọi thứ đã sẵn sàng! Bấm nút bên dưới để mở thanh Chat Trợ giảng AI (Ctrl+Shift+A) và thử tạo ngay 5 câu trắc nghiệm dưới dạng thẻ Xem trước có thể Chèn lên bảng (có Undo).",
            "AiTour.S7Tip",
            "Luôn kiểm tra lại dấu tiếng Việt và công thức toán trước khi chiếu cho học sinh.",
            "\uE99A"
        ),
    ];

    private void StartAiKeyTour(int step = 0)
    {
        if (Presenting)
            return;
        if (!RequirePremium(AiLoc("Ai.Title", "Trợ giảng AI (BYOK)")))
            return;

        CloseOnboarding(persist: true, startTour: false);
        CloseTour(persist: false);
        CloseAiKeyTour();

        var specs = AiTourSteps();
        _aiTourStep = Math.Clamp(step, 0, specs.Length - 1);

        _aiTourOverlay = new Grid
        {
            Background = Brush(Color.FromArgb(165, 8, 13, 17)),
            RequestedTheme = _theme.XamlTheme,
            IsHitTestVisible = true,
        };
        Canvas.SetZIndex(_aiTourOverlay, 26);

        _aiTourCard = BuildAiTourCard();
        _aiTourOverlay.Children.Add(_aiTourCard);
        View.Children.Add(_aiTourOverlay);

        UpdateAiTourStep();
        UpdateWritingInput();
    }

    private void CloseAiKeyTour()
    {
        if (_aiTourOverlay == null)
            return;
        View.Children.Remove(_aiTourOverlay);
        _aiTourOverlay = null;
        _aiTourCard = null;
        _aiTourBadge = _aiTourTitle = _aiTourBody = _aiTourTip = _aiTourFeedback = null;
        _aiTourIcon = null;
        _aiTourDots = null;
        _aiTourActionHost = null;
        _aiTourBackBtn = _aiTourNextBtn = null;
        UpdateWritingInput();
    }

    private bool HandleAiTourKey(int virtualKey)
    {
        if (!IsAiTourOpen)
            return false;
        if (virtualKey == 0x1B) // Escape
        {
            CloseAiKeyTour();
            return true;
        }
        return false;
    }

    private Border BuildAiTourCard()
    {
        _aiTourBadge = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.AccentBrush,
        };
        var badgePill = new Border
        {
            Background = _theme.ActiveChip,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _aiTourBadge,
        };

        _aiTourIcon = new FontIcon
        {
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 16,
            Foreground = _theme.AccentBrush,
            Margin = new Thickness(8, 0, 0, 0),
        };

        var closeBtn = Button(Loc.T("Tour.Skip"), "\uE8BB", CloseAiKeyTour);
        closeBtn.Padding = new Thickness(6, 2, 6, 2);
        closeBtn.MinHeight = 26;

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _aiTourIcon.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(_aiTourIcon, 1);
        Grid.SetColumn(closeBtn, 2);
        topRow.Children.Add(badgePill);
        topRow.Children.Add(_aiTourIcon);
        topRow.Children.Add(closeBtn);

        _aiTourTitle = new TextBlock
        {
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        _aiTourBody = new TextBlock
        {
            FontSize = 13,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 19,
        };
        _aiTourTip = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };
        var tipCard = DialogSectionCard(_aiTourTip, Color.FromArgb(255, 0, 134, 120));

        _aiTourActionHost = new StackPanel { Spacing = 8 };
        _aiTourFeedback = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        _aiTourDots = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _aiTourBackBtn = Button(Loc.T("Tour.Back"), null, () =>
        {
            if (_aiTourStep > 0)
            {
                _aiTourStep--;
                UpdateAiTourStep();
            }
        });
        _aiTourNextBtn = new Button
        {
            Background = _theme.AccentBrush,
            Foreground = Brush(Colors.White),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 6, 14, 6),
            FontWeight = FontWeights.SemiBold,
        };
        _aiTourNextBtn.Click += (_, _) =>
        {
            var total = AiTourSteps().Length;
            if (_aiTourStep < total - 1)
            {
                _aiTourStep++;
                UpdateAiTourStep();
            }
            else
            {
                CloseAiKeyTour();
            }
        };

        var footer = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(_aiTourDots);
        var navRow = Row();
        navRow.Spacing = 6;
        navRow.Children.Add(_aiTourBackBtn);
        navRow.Children.Add(_aiTourNextBtn);
        Grid.SetColumn(navRow, 2);
        footer.Children.Add(navRow);

        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(topRow);
        stack.Children.Add(_aiTourTitle);
        stack.Children.Add(_aiTourBody);
        stack.Children.Add(tipCard);
        stack.Children.Add(_aiTourActionHost);
        stack.Children.Add(_aiTourFeedback);
        stack.Children.Add(footer);

        return new Border
        {
            Width = 492,
            MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(22, 18, 22, 18),
            CornerRadius = new CornerRadius(18),
            Background = _theme.DockBackground,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            RequestedTheme = _theme.XamlTheme,
            Child = stack,
        };
    }

    private void UpdateAiTourStep()
    {
        if (_aiTourCard == null || _aiTourActionHost == null || _aiTourFeedback == null)
            return;

        var specs = AiTourSteps();
        var spec = specs[_aiTourStep];
        var green = Color.FromArgb(255, 28, 152, 92);
        var red = Color.FromArgb(255, 204, 74, 65);
        var amber = Color.FromArgb(255, 202, 114, 24);

        _aiTourBadge!.Text = Loc.F("Tour.StepFormat", _aiTourStep + 1, specs.Length);
        _aiTourIcon!.Glyph = spec.Glyph;
        _aiTourTitle!.Text = AiLoc(spec.TitleKey, spec.FallbackTitle);
        _aiTourBody!.Text = AiLoc(spec.BodyKey, spec.FallbackBody);
        _aiTourTip!.Text = "💡 " + AiLoc(spec.TipKey, spec.FallbackTip);
        _aiTourBackBtn!.IsEnabled = _aiTourStep > 0;
        _aiTourNextBtn!.Content = _aiTourStep == specs.Length - 1 ? Loc.T("Tour.Finish") : Loc.T("Tour.Next");

        _aiTourDots!.Children.Clear();
        for (int i = 0; i < specs.Length; i++)
        {
            bool active = i == _aiTourStep;
            _aiTourDots.Children.Add(new Border
            {
                Width = active ? 18 : 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = active ? _theme.AccentBrush : _theme.DockBorder,
            });
        }

        _aiTourActionHost.Children.Clear();
        _aiTourFeedback.Visibility = Visibility.Collapsed;
        _aiTourFeedback.Text = string.Empty;

        var profile = AiConfig.GetActiveProfile();

        switch (_aiTourStep)
        {
            case 1: // Step 2: Provider quick select + 18+ consent
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                void PickProvider(AiProviderKind kind, string label)
                {
                    var p = AiConfig.GetOrCreateProfileForProvider(kind);
                    AiConfig.SetActiveProfile(p.Id);
                    AiConfig.UpdatePrivacy(pr => pr with { Age18Confirmed = true, TermsAccepted = true });
                    _aiTourFeedback.Visibility = Visibility.Visible;
                    _aiTourFeedback.Foreground = Brush(green);
                    _aiTourFeedback.Text = AiLocF("AiTour.PickedProvider", "✓ Đã chọn {0} ({1}).", label, p.ModelId);
                }
                row.Children.Add(AiIconButton("Gemini", "\uE99A", () => PickProvider(AiProviderKind.Gemini, "Google Gemini"), primary: true));
                row.Children.Add(AiIconButton("OpenAI", "\uE99A", () => PickProvider(AiProviderKind.OpenAI, "OpenAI")));
                row.Children.Add(AiIconButton("Claude", "\uE99A", () => PickProvider(AiProviderKind.Claude, "Claude")));
                row.Children.Add(AiIconButton("Ollama", "\uE7F4", () => PickProvider(AiProviderKind.Ollama, "Ollama (Local)")));
                _aiTourActionHost.Children.Add(row);
                break;
            }
            case 2: // Step 3: Open aistudio.google.com/apikey
            {
                var openUrlBtn = AiIconButton(
                    AiLoc("AiTour.OpenStudioBtn", "Mở aistudio.google.com/apikey"),
                    "\uE8A7",
                    () =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(GeminiApiKeyStudioUrl) { UseShellExecute = true });
                            _aiTourFeedback.Visibility = Visibility.Visible;
                            _aiTourFeedback.Foreground = Brush(green);
                            _aiTourFeedback.Text = AiLoc("AiTour.OpenedStudio", "Đã mở trình duyệt. Sau khi Copy API key, bấm Tiếp theo.");
                        }
                        catch (Exception ex)
                        {
                            _aiTourFeedback.Visibility = Visibility.Visible;
                            _aiTourFeedback.Foreground = Brush(amber);
                            _aiTourFeedback.Text = ex.Message;
                        }
                    },
                    primary: true
                );
                _aiTourActionHost.Children.Add(openUrlBtn);
                break;
            }
            case 3: // Step 4: Paste key (Ctrl+V) directly in tour
            {
                var keyInput = new PasswordBox
                {
                    PlaceholderText = AiLoc("Ai.ApiKeyPlaceholder", "Dán API Key vào đây (Ctrl+V)…"),
                    Password = AiVault.GetKey(profile.Id) ?? string.Empty,
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(AiIconButton(
                    AiLoc("AiTour.SaveKeyBtn", "Lưu khóa vào Credential Locker"),
                    "\uE74E",
                    () =>
                    {
                        if (string.IsNullOrWhiteSpace(keyInput.Password))
                        {
                            _aiTourFeedback.Visibility = Visibility.Visible;
                            _aiTourFeedback.Foreground = Brush(amber);
                            _aiTourFeedback.Text = AiLoc("AiTour.EmptyKeyHint", "Hãy dán API Key vào ô phía trên trước khi lưu.");
                            return;
                        }
                        AiConfig.UpdatePrivacy(pr => pr with { Age18Confirmed = true, TermsAccepted = true });
                        AiVault.SaveKey(profile.Id, keyInput.Password);
                        _aiTourFeedback.Visibility = Visibility.Visible;
                        _aiTourFeedback.Foreground = Brush(green);
                        _aiTourFeedback.Text = AiLoc("Ai.KeySaved", "✓ Đã lưu API Key an toàn vào Credential Locker.");
                    },
                    primary: true
                ));
                row.Children.Add(AiIconButton(
                    AiLoc("Ai.OpenSettings", "Mở Cài đặt AI"),
                    "\uE713",
                    () =>
                    {
                        CloseAiKeyTour();
                        ShowSettings(4);
                    }
                ));
                _aiTourActionHost.Children.Add(keyInput);
                _aiTourActionHost.Children.Add(row);
                break;
            }
            case 4: // Step 5: Test Connection + Troubleshooting hints (keeps current step on error!)
            {
                var testBtn = AiIconButton(
                    AiLoc("Ai.TestConnection", "Kiểm tra kết nối ngay"),
                    "\uE9D9",
                    async () =>
                    {
                        try
                        {
                            var active = AiConfig.GetActiveProfile();
                            _aiTourFeedback.Visibility = Visibility.Visible;
                            _aiTourFeedback.Foreground = _theme.TextSecondary;
                            _aiTourFeedback.Text = AiLoc("Ai.TestingPing", "Đang kiểm tra kết nối (ping nhỏ, không gửi ghi chú)…");
                            var res = await AiClient.TestConnectionAsync(active, AiVault.GetKey(active.Id));
                            if (_aiTourFeedback == null)
                                return;
                            if (res.Success)
                            {
                                _aiTourFeedback.Foreground = Brush(green);
                                _aiTourFeedback.Text = $"✓ {res.Message}";
                            }
                            else
                            {
                                _aiTourFeedback.Foreground = Brush(red);
                                string troubleshoot = res.Error?.Kind switch
                                {
                                    AiErrorKind.Auth401Or403 => AiLoc("AiTour.Fix401", "Gợi ý: Key bị thiếu ký tự, thừa dấu cách, hoặc chưa bật API. Quay lại Bước 4 để dán lại."),
                                    AiErrorKind.RateLimit429 => AiLoc("AiTour.Fix429", "Gợi ý: Đã chạm giới hạn lượt/phút (429). Chờ 30 giây rồi thử lại hoặc đổi mô hình Flash."),
                                    AiErrorKind.Network or AiErrorKind.Timeout => AiLoc("AiTour.FixNet", "Gợi ý: Kiểm tra kết nối Internet, tường lửa hoặc VPN (nếu dùng Ollama, kiểm tra đã bật server)."),
                                    _ => res.Error?.Hint ?? string.Empty,
                                };
                                _aiTourFeedback.Text = $"✕ {res.Message}\n{troubleshoot}";
                            }
                        }
                        catch (Exception ex)
                        {
                            if (_aiTourFeedback != null)
                            {
                                _aiTourFeedback.Visibility = Visibility.Visible;
                                _aiTourFeedback.Foreground = Brush(red);
                                _aiTourFeedback.Text = $"✕ {AiAgentGuard.ScrubSecretsFromText(ex.Message)}";
                            }
                        }
                    },
                    primary: true
                );
                _aiTourActionHost.Children.Add(testBtn);
                break;
            }
            case 5: // Step 6: Set monthly budget
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var usd in new[] { 2.0, 5.0, 10.0, 20.0 })
                {
                    double limit = usd;
                    bool current = Math.Abs(AiConfig.Data.Budget.MonthlyLimitUsd - limit) < 0.01;
                    row.Children.Add(AiIconButton(
                        $"${limit:0}/tháng",
                        "\uE8C7",
                        () =>
                        {
                            AiConfig.UpdateBudget(b => b with { MonthlyLimitUsd = limit, WarnAtPercent = 80, StopAtPercent = 100 });
                            _aiTourFeedback.Visibility = Visibility.Visible;
                            _aiTourFeedback.Foreground = Brush(green);
                            _aiTourFeedback.Text = AiLocF(
                                "AiTour.BudgetSet",
                                "✓ Đã đặt hạn mức ${0:0}/tháng (cảnh báo ở 80%, tự dừng hỏi xác nhận ở 100%).",
                                limit
                            );
                        },
                        primary: current
                    ));
                }
                _aiTourActionHost.Children.Add(row);
                break;
            }
            case 6: // Step 7: Try generating 5 MCQs in Chat
            {
                var tryBtn = AiIconButton(
                    AiLoc("AiTour.TryMcqBtn", "Mở Chat AI & Tạo 5 câu trắc nghiệm"),
                    "\uE99A",
                    () =>
                    {
                        CloseAiKeyTour();
                        TriggerAiQuickMcqFromTour();
                    },
                    primary: true
                );
                _aiTourActionHost.Children.Add(tryBtn);
                break;
            }
        }
    }
}
