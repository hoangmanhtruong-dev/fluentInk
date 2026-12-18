using System.Globalization;
using System.IO;
using FluentInk.UI.Services;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private AiConfigStore? _aiConfig;
    private AiKeyVault? _aiVault;
    private AiProviderClient? _aiClient;

    private string AiStorageRoot =>
        Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR") is { Length: > 0 } testDir
            ? testDir
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FluentInk"
            );

    private AiConfigStore AiConfig => _aiConfig ??= new AiConfigStore(AiStorageRoot);

    private AiKeyVault AiVault =>
        _aiVault ??= new AiKeyVault(
            Path.Combine(AiStorageRoot, "vault"),
            preferFallbackOnly: !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR"))
        );

    private AiProviderClient AiClient => _aiClient ??= new AiProviderClient();

    private string CurrentAiNotebookKey()
    {
        var path = InPdf ? (_pdfProjectPath ?? _pdfName) : _path;
        if (!string.IsNullOrWhiteSpace(path))
            return Path.GetFullPath(path);
        return InPdf ? "pdf:unsaved" : "notebook:unsaved";
    }

    private static string AiLoc(string key, string fallback)
    {
        var value = Loc.T(key);
        return string.Equals(value, key, StringComparison.Ordinal) ? fallback : value;
    }

    private static string AiLocF(string key, string fallbackFormat, params object[] args)
    {
        var value = Loc.T(key);
        string fmt = string.Equals(value, key, StringComparison.Ordinal) ? fallbackFormat : value;
        return string.Format(CultureInfo.CurrentCulture, fmt, args);
    }

    private static Button AiIconButton(string label, string glyph, Action onClick, bool primary = false)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var btn = new Button
        {
            Content = row,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(11, 5, 11, 5),
            MinHeight = 32,
        };
        if (primary)
        {
            btn.Background = Brush(Color.FromArgb(255, 0, 115, 104));
            btn.Foreground = Brush(Colors.White);
            btn.BorderThickness = new Thickness(0);
        }
        AutomationProperties.SetName(btn, label);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static ContentDialog? FindAncestorContentDialog(DependencyObject? start)
    {
        DependencyObject? cur = start;
        while (cur != null)
        {
            if (cur is ContentDialog dlg)
                return dlg;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    private void CloseSettingsDialogAndRun(FrameworkElement host, Action nextAction)
    {
        var dlg = FindAncestorContentDialog(host) ?? _activeNotice;
        if (dlg != null)
            dlg.Hide();
        _ = _window.Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(80);
            if (!_closing && !_closeAfterOperation)
                nextAction();
        });
    }

    private void DisposeAiServices()
    {
        CloseAiKeyTour();
        DisposeAiChat();
        _aiClient?.Dispose();
        _aiClient = null;
    }

    partial void BuildAiSettingsTab(StackPanel host)
    {
        host.Children.Clear();
        host.Spacing = 12;

        if (!HasPremium)
        {
            BuildAiPremiumLockCard(host);
            return;
        }

        var privacy = AiConfig.Data.Privacy;
        if (!privacy.Age18Confirmed || !privacy.TermsAccepted)
        {
            BuildAiConsentGate(host);
            return;
        }

        BuildAiFullSettings(host);
    }

    private void BuildAiPremiumLockCard(StackPanel host)
    {
        var premiumAccent = Color.FromArgb(255, 110, 80, 182);
        var tealAccent = Color.FromArgb(255, 0, 134, 120);

        var lockStack = new StackPanel { Spacing = 10 };
        var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        headerRow.Children.Add(new FontIcon
        {
            Glyph = "\uE72E",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 18,
            Foreground = Brush(premiumAccent),
        });
        headerRow.Children.Add(new TextBlock
        {
            Text = AiLoc("Ai.PremiumLockTitle", "Trợ giảng AI (BYOK) — Tính năng FluentInk Premium"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        lockStack.Children.Add(headerRow);

        lockStack.Children.Add(new TextBlock
        {
            Text = AiLoc(
                "Ai.PremiumLockBody",
                "Mở khóa thanh chat Trợ giảng AI (Ctrl+Shift+A), lưu API Key an toàn bằng Windows Credential Locker, hạn mức chi phí tháng 80%/100%, che tên học sinh và Tour 7 bước lấy API key."
            ),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = _theme.TextSecondary,
        });

        var byokNote = new TextBlock
        {
            Text = AiLoc(
                "Ai.ByokNotice",
                "Minh bạch chi phí BYOK: FluentInk Premium mở khóa giao diện và lớp bảo vệ riêng tư; tiền gọi API (nếu dùng Gemini / OpenAI / Claude / OpenRouter) do người dùng trả trực tiếp cho nhà cung cấp. Hoặc dùng miễn phí 100% offline qua Ollama / LM Studio."
            ),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };
        lockStack.Children.Add(DialogSectionCard(byokNote, tealAccent));

        var upgradeBtn = AiIconButton(
            AiLoc("Ai.UpgradeBtn", "Nâng cấp FluentInk Premium"),
            "\uE735",
            () => CloseSettingsDialogAndRun(host, () => ShowPremium(AiLoc("Ai.Title", "Trợ giảng AI (BYOK)"))),
            primary: true
        );
        lockStack.Children.Add(upgradeBtn);

        host.Children.Add(DialogSectionCard(lockStack, premiumAccent));

        var featuresStack = new StackPanel { Spacing = 6 };
        featuresStack.Children.Add(new TextBlock
        {
            Text = AiLoc("Ai.FeatureSummaryTitle", "Bao gồm trong Trợ giảng AI V4.3"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
        });
        featuresStack.Children.Add(new TextBlock
        {
            Text = AiLoc(
                "Ai.FeatureSummaryBody",
                "• Hỗ trợ Gemini, OpenAI, Claude, OpenRouter và Ollama / LM Studio offline\n"
                + "• API Key lưu cục bộ trong Windows Credential Locker (không bao giờ lưu vào .fink hay crash.log)\n"
                + "• Kiểm soát riêng tư: Xem trước trước khi gửi, che tên học sinh, cờ 'AI không được đọc'\n"
                + "• Agent 4 cấp quyền (Đọc / Soạn / Sửa / Ra ngoài), chống Prompt Injection, tối đa 8 bước"
            ),
            FontSize = 12,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        });
        host.Children.Add(DialogSectionCard(featuresStack));
    }

    private void BuildAiConsentGate(StackPanel host)
    {
        var warnAccent = Color.FromArgb(255, 202, 114, 24);
        var stack = new StackPanel { Spacing = 10 };

        stack.Children.Add(new TextBlock
        {
            Text = AiLoc("Ai.ConsentTitle", "Xác nhận độ tuổi & Bảo vệ dữ liệu trước khi dùng AI"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        stack.Children.Add(new TextBlock
        {
            Text = AiLoc(
                "Ai.ConsentBody",
                "Theo Luật Bảo vệ dữ liệu cá nhân 91/2025 và điều khoản API của nhà cung cấp:\n"
                + "• Bạn cần đủ 18 tuổi để sử dụng API AI (đặc biệt Google Gemini API).\n"
                + "• Với gói Gemini API miễn phí, nhà cung cấp có thể dùng nội dung gửi lên để cải thiện sản phẩm — KHÔNG gửi họ tên học sinh, điểm số hay bài làm nhận diện được cá nhân.\n"
                + "• FluentInk luôn mặc định bật 'Xem trước trước khi gửi', 'Che tên học sinh' và KHÔNG BAO GIỜ tự gửi tệp ghi âm."
            ),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Foreground = _theme.TextSecondary,
        });

        var ageCheck = new CheckBox
        {
            Content = AiLoc("Ai.ConsentAge18", "Tôi xác nhận đã đủ 18 tuổi và tự chịu trách nhiệm quản lý API Key của mình."),
            IsChecked = AiConfig.Data.Privacy.Age18Confirmed,
        };
        var pdplCheck = new CheckBox
        {
            Content = AiLoc("Ai.ConsentPdpl", "Tôi đã hiểu lưu ý Luật BVDLCN 91/2025 và cảnh báo riêng tư gói Gemini miễn phí."),
            IsChecked = AiConfig.Data.Privacy.TermsAccepted,
        };
        var confirmBtn = AiIconButton(
            AiLoc("Ai.ConsentConfirm", "Xác nhận & Mở cài đặt AI"),
            "\uE73E",
            () =>
            {
                AiConfig.UpdatePrivacy(p => p with { Age18Confirmed = true, TermsAccepted = true });
                BuildAiSettingsTab(host);
            },
            primary: true
        );

        void RefreshEnabled() => confirmBtn.IsEnabled = ageCheck.IsChecked == true && pdplCheck.IsChecked == true;
        ageCheck.Checked += (_, _) => RefreshEnabled();
        ageCheck.Unchecked += (_, _) => RefreshEnabled();
        pdplCheck.Checked += (_, _) => RefreshEnabled();
        pdplCheck.Unchecked += (_, _) => RefreshEnabled();
        RefreshEnabled();

        stack.Children.Add(ageCheck);
        stack.Children.Add(pdplCheck);
        stack.Children.Add(confirmBtn);
        host.Children.Add(DialogSectionCard(stack, warnAccent));
    }

    private void BuildAiFullSettings(StackPanel host)
    {
        var teal = Color.FromArgb(255, 0, 134, 120);
        var amber = Color.FromArgb(255, 202, 114, 24);
        var red = Color.FromArgb(255, 204, 74, 65);
        var green = Color.FromArgb(255, 28, 152, 92);

        AiProfile active = AiConfig.GetActiveProfile();

        // ── Status & Quick Action Bar ──
        var statusText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var statusPill = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 4, 10, 4),
            Child = statusText,
            VerticalAlignment = VerticalAlignment.Center,
        };

        void SetStatusBadge(string state, string detail, Color badgeColor)
        {
            statusText.Text = string.IsNullOrEmpty(detail) ? state : $"{state} · {detail}";
            statusText.Foreground = Brush(badgeColor);
            statusPill.Background = Brush(Color.FromArgb(_theme.IsDark ? (byte)65 : (byte)28, badgeColor.R, badgeColor.G, badgeColor.B));
        }

        void RefreshInitialStatus(AiProfile p)
        {
            if (!p.RequiresApiKey)
                SetStatusBadge(AiLoc("Ai.StatusReady", "Sẵn sàng"), p.ModelId, green);
            else if (AiVault.HasKey(p.Id))
                SetStatusBadge(AiLoc("Ai.StatusReady", "Đã lưu key"), p.ModelId, teal);
            else
                SetStatusBadge(AiLoc("Ai.StatusUnconfigured", "Chưa cấu hình key"), p.Name, amber);
        }
        RefreshInitialStatus(active);

        var topActions = new StackPanel { Spacing = 8 };
        var topRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        topRow.Children.Add(statusPill);
        topActions.Children.Add(topRow);

        var quickBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        quickBtns.Children.Add(AiIconButton(
            AiLoc("Ai.StartTourBtn", "Tour 7 bước lấy API Key"),
            "\uE768",
            () => CloseSettingsDialogAndRun(host, () => StartAiKeyTour(0)),
            primary: true
        ));
        quickBtns.Children.Add(AiIconButton(
            AiLoc("Ai.OpenChatBtn", "Mở thanh Chat AI (Ctrl+Shift+A)"),
            "\uE8BD",
            () => CloseSettingsDialogAndRun(host, OpenAiChatPanel)
        ));
        topActions.Children.Add(quickBtns);
        host.Children.Add(DialogSectionCard(topActions, teal));

        // ── Section 1: Provider & Model Profile ──
        var providerItems = new[]
        {
            (AiProviderKind.Gemini, "Google Gemini"),
            (AiProviderKind.OpenAI, "OpenAI"),
            (AiProviderKind.Claude, "Anthropic Claude"),
            (AiProviderKind.OpenRouter, "OpenRouter"),
            (AiProviderKind.Ollama, "Ollama (Local · Offline)"),
            (AiProviderKind.LmStudio, "LM Studio (Local · Offline)"),
        };

        var providerBox = new ComboBox
        {
            Header = AiLoc("Ai.ProviderHeader", "Nhà cung cấp AI"),
            ItemsSource = providerItems.Select(x => x.Item2).ToArray(),
            SelectedIndex = Math.Max(0, Array.FindIndex(providerItems, x => x.Item1 == active.Provider)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var geminiWarnCard = DialogSectionCard(
            new TextBlock
            {
                Text = AiLoc(
                    "Ai.GeminiFreeWarning",
                    "Lưu ý Gemini API miễn phí: KHÔNG gửi họ tên học sinh, điểm số hoặc bài làm định danh khi dùng key miễn phí."
                ),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            },
            amber
        );
        geminiWarnCard.Visibility = active.Provider == AiProviderKind.Gemini
            ? Visibility.Visible
            : Visibility.Collapsed;

        var endpointBox = new TextBox
        {
            Header = AiLoc("Ai.EndpointHeader", "Địa chỉ Endpoint"),
            Text = active.EndpointUrl,
            PlaceholderText = "https://...",
        };
        var modelBox = new TextBox
        {
            Header = AiLoc("Ai.ModelHeader", "Mã mô hình chính (Model ID)"),
            Text = active.ModelId,
        };
        var fallbackBox = new TextBox
        {
            Header = AiLoc("Ai.FallbackModelHeader", "Mô hình dự phòng (khi lỗi 5xx / timeout)"),
            Text = active.FallbackModelId ?? "",
            PlaceholderText = "gemini-2.0-flash",
        };
        var visionToggle = new ToggleSwitch
        {
            Header = AiLoc("Ai.SupportsVision", "Mô hình hỗ trợ đọc ảnh (Vision)"),
            IsOn = active.SupportsVision,
            OnContent = AiLoc("Common.On", "Bật"),
            OffContent = AiLoc("Common.Off", "Tắt"),
        };

        var modelPicker = new ComboBox
        {
            Header = AiLoc("Ai.ModelPickerHeader", "Chọn nhanh từ danh sách mô hình"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        };
        var loadedModels = new List<AiModelInfo>();
        var modelCapsText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };

        void UpdateCapsLabel(AiProfile p)
        {
            var caps = new List<string>();
            if (p.SupportsVision) caps.Add("👁 Vision");
            if (p.SupportsTools) caps.Add("🔧 Tools");
            if (p.SupportsStreaming) caps.Add("⚡ Streaming");
            modelCapsText.Text = caps.Count > 0
                ? string.Join("  ·  ", caps)
                : AiLoc("Ai.TextOnlyCap", "Chỉ văn bản (Text-only)");
        }
        UpdateCapsLabel(active);

        void SaveCurrentProfileEdits()
        {
            active = active with
            {
                EndpointUrl = string.IsNullOrWhiteSpace(endpointBox.Text)
                    ? AiProfile.CreatePreset(active.Provider).EndpointUrl
                    : endpointBox.Text.Trim(),
                ModelId = string.IsNullOrWhiteSpace(modelBox.Text)
                    ? AiProfile.CreatePreset(active.Provider).ModelId
                    : modelBox.Text.Trim(),
                FallbackModelId = string.IsNullOrWhiteSpace(fallbackBox.Text)
                    ? null
                    : fallbackBox.Text.Trim(),
                SupportsVision = visionToggle.IsOn,
            };
            AiConfig.UpsertProfile(active);
            AiConfig.SetActiveProfile(active.Id);
            UpdateCapsLabel(active);
        }

        // ── Section 2: Secure API Key (Windows Credential Locker) ──
        var keyBox = new PasswordBox
        {
            Header = AiLoc("Ai.ApiKeyHeader", "API Key (Lưu bảo mật trong Windows Credential Locker)"),
            PlaceholderText = AiLoc("Ai.ApiKeyPlaceholder", "Dán API Key vào đây (Ctrl+V)…"),
            Password = AiVault.GetKey(active.Id) ?? string.Empty,
            PasswordRevealMode = PasswordRevealMode.Hidden,
        };
        var keyHintText = new TextBlock
        {
            Text = AiLoc(
                "Ai.VaultSecurityNote",
                "Khóa API được mã hóa cục bộ qua Windows Credential Locker (DPAPI fallback ở bản dev) — tuyệt đối không lưu vào .fink, settings.json hay crash.log."
            ),
            FontSize = 11.5,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };
        var testOutput = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        bool showingKey = false;
        Button showBtn = null!;
        showBtn = AiIconButton(
            AiLoc("Ai.ShowKey", "Hiện"),
            "\uE890",
            () =>
            {
                showingKey = !showingKey;
                keyBox.PasswordRevealMode = showingKey
                    ? PasswordRevealMode.Visible
                    : PasswordRevealMode.Hidden;
                if (showBtn.Content is StackPanel sp && sp.Children.Count > 1 && sp.Children[1] is TextBlock tb)
                    tb.Text = showingKey ? AiLoc("Ai.HideKey", "Ẩn") : AiLoc("Ai.ShowKey", "Hiện");
            }
        );

        var saveKeyBtn = AiIconButton(
            AiLoc("Ai.SaveKey", "Lưu key"),
            "\uE74E",
            () =>
            {
                SaveCurrentProfileEdits();
                AiVault.SaveKey(active.Id, keyBox.Password);
                RefreshInitialStatus(active);
                testOutput.Visibility = Visibility.Visible;
                testOutput.Foreground = Brush(green);
                testOutput.Text = AiVault.HasKey(active.Id)
                    ? AiLoc("Ai.KeySaved", "Đã lưu API Key an toàn vào Credential Locker.")
                    : AiLoc("Ai.KeyCleared", "Đã xóa API Key khỏi Credential Locker.");
            },
            primary: true
        );

        var clearKeyBtn = AiIconButton(
            AiLoc("Ai.ClearKey", "Xóa key"),
            "\uE74D",
            () =>
            {
                AiVault.DeleteKey(active.Id);
                keyBox.Password = string.Empty;
                RefreshInitialStatus(active);
                testOutput.Visibility = Visibility.Visible;
                testOutput.Foreground = _theme.TextSecondary;
                testOutput.Text = AiLoc("Ai.KeyCleared", "Đã xóa API Key khỏi Credential Locker.");
            }
        );

        var testBtn = AiIconButton(
            AiLoc("Ai.TestConnection", "Kiểm tra kết nối"),
            "\uE9D9",
            async () =>
            {
                try
                {
                    SaveCurrentProfileEdits();
                    if (!string.IsNullOrWhiteSpace(keyBox.Password))
                        AiVault.SaveKey(active.Id, keyBox.Password);
                    SetStatusBadge(AiLoc("Ai.StatusTesting", "Đang kiểm tra…"), active.ModelId, teal);
                    testOutput.Visibility = Visibility.Visible;
                    testOutput.Foreground = _theme.TextSecondary;
                    testOutput.Text = AiLoc("Ai.TestingPing", "Đang gửi yêu cầu ping nhỏ (không đính kèm ghi chú)…");
                    var res = await AiClient.TestConnectionAsync(active, AiVault.GetKey(active.Id));
                    if (res.Success)
                    {
                        SetStatusBadge(AiLoc("Ai.StatusReady", "Sẵn sàng"), $"{res.LatencyMs} ms", green);
                        testOutput.Foreground = Brush(green);
                        testOutput.Text = $"✓ {res.Message}";
                    }
                    else
                    {
                        SetStatusBadge(AiLoc("Ai.StatusError", "Lỗi kết nối"), res.Error?.Code ?? "ERR", red);
                        testOutput.Foreground = Brush(red);
                        testOutput.Text = $"✕ {res.Message}";
                    }
                }
                catch (Exception ex)
                {
                    SetStatusBadge(AiLoc("Ai.StatusError", "Lỗi kết nối"), "ERR", red);
                    testOutput.Visibility = Visibility.Visible;
                    testOutput.Foreground = Brush(red);
                    testOutput.Text = $"✕ {AiAgentGuard.ScrubSecretsFromText(ex.Message, keyBox.Password)}";
                }
            }
        );

        var loadModelsBtn = AiIconButton(
            AiLoc("Ai.LoadModels", "Tải danh sách mô hình"),
            "\uE72C",
            async () =>
            {
                try
                {
                    SaveCurrentProfileEdits();
                    if (!string.IsNullOrWhiteSpace(keyBox.Password))
                        AiVault.SaveKey(active.Id, keyBox.Password);
                    var list = await AiClient.ListModelsAsync(active, AiVault.GetKey(active.Id));
                    loadedModels.Clear();
                    loadedModels.AddRange(list);
                    modelPicker.ItemsSource = loadedModels
                        .Select(m => $"{m.Id}  {(m.SupportsVision ? "[Vision]" : "[Text]")}{(m.SupportsTools ? " [Tools]" : "")}")
                        .ToArray();
                    modelPicker.Visibility = loadedModels.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                    int sel = loadedModels.FindIndex(m => string.Equals(m.Id, active.ModelId, StringComparison.OrdinalIgnoreCase));
                    if (sel >= 0)
                        modelPicker.SelectedIndex = sel;
                }
                catch
                {
                }
            }
        );

        modelPicker.SelectionChanged += (_, _) =>
        {
            if (modelPicker.SelectedIndex >= 0 && modelPicker.SelectedIndex < loadedModels.Count)
            {
                var chosen = loadedModels[modelPicker.SelectedIndex];
                modelBox.Text = chosen.Id;
                visionToggle.IsOn = chosen.SupportsVision;
                active = active with
                {
                    ModelId = chosen.Id,
                    SupportsVision = chosen.SupportsVision,
                    SupportsTools = chosen.SupportsTools,
                    SupportsStreaming = chosen.SupportsStreaming,
                };
                AiConfig.UpsertProfile(active);
                UpdateCapsLabel(active);
            }
        };

        // ── Section 3: Pricing & Monthly Budget ──
        var inputPriceBox = new TextBox
        {
            Header = AiLoc("Ai.InputPriceHeader", "Giá Input ($ / 1M token)"),
            Text = active.InputPricePer1M.ToString("0.###", CultureInfo.InvariantCulture),
        };
        var outputPriceBox = new TextBox
        {
            Header = AiLoc("Ai.OutputPriceHeader", "Giá Output ($ / 1M token)"),
            Text = active.OutputPricePer1M.ToString("0.###", CultureInfo.InvariantCulture),
        };
        var budgetLimitBox = new TextBox
        {
            Header = AiLoc("Ai.MonthlyBudgetHeader", "Hạn mức chi phí tháng (USD · 0 = không giới hạn)"),
            Text = AiConfig.Data.Budget.MonthlyLimitUsd.ToString("0.##", CultureInfo.InvariantCulture),
        };

        var budgetBar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8 };
        var budgetSummaryText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };

        void RefreshBudgetBar()
        {
            var logs = AiConfig.Data.CallLogs;
            double spent = AiAgentGuard.CalculateMonthlySpendUsd(logs);
            var (pt, ct) = AiAgentGuard.CalculateMonthlyTokens(logs);
            double limit = AiConfig.Data.Budget.MonthlyLimitUsd;
            var status = AiAgentGuard.EvaluateBudget(AiConfig.Data.Budget, spent);
            double pct = limit > 0 ? Math.Min(100, (spent / limit) * 100.0) : 0;
            budgetBar.Value = pct;
            budgetBar.Foreground = Brush(status switch
            {
                AiBudgetStatus.Limit100 => red,
                AiBudgetStatus.Warning80 => amber,
                _ => teal,
            });
            string limitLabel = limit > 0 ? $"${limit:0.00}" : AiLoc("Ai.Unlimited", "Không giới hạn");
            budgetSummaryText.Text = AiLocF(
                "Ai.BudgetUsageFormat",
                "Tháng này: {0:N0} token vào + {1:N0} token ra · Ước tính ${2:0.000} / {3} (cảnh báo 80%, tự dừng 100%)",
                pt,
                ct,
                spent,
                limitLabel
            );
        }
        RefreshBudgetBar();

        void ApplyBudgetAndPricing()
        {
            if (double.TryParse(inputPriceBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var inP) && inP >= 0)
                active = active with { InputPricePer1M = inP };
            if (double.TryParse(outputPriceBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var outP) && outP >= 0)
                active = active with { OutputPricePer1M = outP };
            AiConfig.UpsertProfile(active);

            if (double.TryParse(budgetLimitBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lim) && lim >= 0)
                AiConfig.UpdateBudget(b => b with { MonthlyLimitUsd = lim, WarnAtPercent = 80, StopAtPercent = 100 });
            RefreshBudgetBar();
        }

        inputPriceBox.LostFocus += (_, _) => ApplyBudgetAndPricing();
        outputPriceBox.LostFocus += (_, _) => ApplyBudgetAndPricing();
        budgetLimitBox.LostFocus += (_, _) => ApplyBudgetAndPricing();
        endpointBox.LostFocus += (_, _) => SaveCurrentProfileEdits();
        modelBox.LostFocus += (_, _) => SaveCurrentProfileEdits();
        fallbackBox.LostFocus += (_, _) => SaveCurrentProfileEdits();
        visionToggle.Toggled += (_, _) => SaveCurrentProfileEdits();

        providerBox.SelectionChanged += (_, _) =>
        {
            if (providerBox.SelectedIndex < 0 || providerBox.SelectedIndex >= providerItems.Length)
                return;
            var chosenKind = providerItems[providerBox.SelectedIndex].Item1;
            active = AiConfig.GetOrCreateProfileForProvider(chosenKind);
            AiConfig.SetActiveProfile(active.Id);
            endpointBox.Text = active.EndpointUrl;
            modelBox.Text = active.ModelId;
            fallbackBox.Text = active.FallbackModelId ?? "";
            visionToggle.IsOn = active.SupportsVision;
            inputPriceBox.Text = active.InputPricePer1M.ToString("0.###", CultureInfo.InvariantCulture);
            outputPriceBox.Text = active.OutputPricePer1M.ToString("0.###", CultureInfo.InvariantCulture);
            keyBox.Password = AiVault.GetKey(active.Id) ?? string.Empty;
            keyBox.IsEnabled = active.RequiresApiKey;
            geminiWarnCard.Visibility = active.Provider == AiProviderKind.Gemini
                ? Visibility.Visible
                : Visibility.Collapsed;
            modelPicker.Visibility = Visibility.Collapsed;
            UpdateCapsLabel(active);
            RefreshInitialStatus(active);
        };
        keyBox.IsEnabled = active.RequiresApiKey;

        var profileStack = new StackPanel { Spacing = 8 };
        profileStack.Children.Add(new TextBlock
        {
            Text = AiLoc("Ai.SectionProvider", "1. Hồ sơ nhà cung cấp & Mô hình"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13.5,
        });
        profileStack.Children.Add(providerBox);
        profileStack.Children.Add(geminiWarnCard);
        profileStack.Children.Add(endpointBox);
        profileStack.Children.Add(modelBox);
        profileStack.Children.Add(loadModelsBtn);
        profileStack.Children.Add(modelPicker);
        profileStack.Children.Add(modelCapsText);
        profileStack.Children.Add(fallbackBox);
        profileStack.Children.Add(visionToggle);
        host.Children.Add(DialogSectionCard(profileStack));

        var keyStack = new StackPanel { Spacing = 8 };
        keyStack.Children.Add(new TextBlock
        {
            Text = AiLoc("Ai.SectionKeyVault", "2. Khóa API (BYOK) & Kiểm tra kết nối"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13.5,
        });
        keyStack.Children.Add(keyBox);
        var keyBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        keyBtnRow.Children.Add(showBtn);
        keyBtnRow.Children.Add(saveKeyBtn);
        keyBtnRow.Children.Add(clearKeyBtn);
        keyBtnRow.Children.Add(testBtn);
        keyStack.Children.Add(keyBtnRow);
        keyStack.Children.Add(testOutput);
        keyStack.Children.Add(keyHintText);
        host.Children.Add(DialogSectionCard(keyStack));

        var budgetStack = new StackPanel { Spacing = 8 };
        budgetStack.Children.Add(new TextBlock
        {
            Text = AiLoc("Ai.SectionBudget", "3. Chi phí & Hạn mức tháng"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13.5,
        });
        var priceGrid = new Grid { ColumnSpacing = 8 };
        priceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        priceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(outputPriceBox, 1);
        priceGrid.Children.Add(inputPriceBox);
        priceGrid.Children.Add(outputPriceBox);
        budgetStack.Children.Add(priceGrid);
        budgetStack.Children.Add(budgetLimitBox);
        budgetStack.Children.Add(budgetBar);
        budgetStack.Children.Add(budgetSummaryText);
        host.Children.Add(DialogSectionCard(budgetStack));

        // ── Section 4: Privacy & Safety Controls ──
        var priv = AiConfig.Data.Privacy;
        var previewToggle = new ToggleSwitch
        {
            Header = AiLoc("Ai.PreviewBeforeSend", "Xem trước dữ liệu trước khi gửi đi"),
            IsOn = priv.PreviewBeforeSend,
            OnContent = AiLoc("Common.On", "Bật"),
            OffContent = AiLoc("Common.Off", "Tắt"),
        };
        previewToggle.Toggled += (_, _) =>
            AiConfig.UpdatePrivacy(p => p with { PreviewBeforeSend = previewToggle.IsOn });

        var redactToggle = new ToggleSwitch
        {
            Header = AiLoc("Ai.RedactNames", "Che tên học sinh, email & SĐT tự động"),
            IsOn = priv.RedactStudentNames,
            OnContent = AiLoc("Common.On", "Bật"),
            OffContent = AiLoc("Common.Off", "Tắt"),
        };
        redactToggle.Toggled += (_, _) =>
            AiConfig.UpdatePrivacy(p => p with { RedactStudentNames = redactToggle.IsOn });

        string currentDocKey = CurrentAiNotebookKey();
        var excludeDocToggle = new ToggleSwitch
        {
            Header = AiLoc("Ai.ExcludeNotebook", "Cờ 'Sổ này AI không được đọc'"),
            IsOn = AiConfig.IsNotebookExcluded(currentDocKey),
            OnContent = AiLoc("Ai.ExcludedOn", "Đang chặn AI"),
            OffContent = AiLoc("Ai.ExcludedOff", "Cho phép AI đọc"),
        };
        excludeDocToggle.Toggled += (_, _) =>
            AiConfig.SetNotebookExcluded(currentDocKey, excludeDocToggle.IsOn);

        var audioLockedNote = new TextBlock
        {
            Text = AiLoc("Ai.AudioAlwaysExcluded", "🔒 Tệp ghi âm bài giảng luôn bị loại trừ — không bao giờ tự gửi lên AI."),
            FontSize = 11.5,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };

        var privacyStack = new StackPanel { Spacing = 8 };
        privacyStack.Children.Add(new TextBlock
        {
            Text = AiLoc("Ai.SectionPrivacy", "4. Kiểm soát riêng tư & An toàn Agent"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13.5,
        });
        privacyStack.Children.Add(previewToggle);
        privacyStack.Children.Add(redactToggle);
        privacyStack.Children.Add(excludeDocToggle);
        privacyStack.Children.Add(audioLockedNote);
        host.Children.Add(DialogSectionCard(privacyStack));

        // ── Section 5: Call History Log ──
        var logList = new StackPanel { Spacing = 4 };
        void RefreshCallLogs()
        {
            logList.Children.Clear();
            var recent = AiConfig.Data.CallLogs.TakeLast(15).Reverse().ToList();
            if (recent.Count == 0)
            {
                logList.Children.Add(new TextBlock
                {
                    Text = AiLoc("Ai.LogEmpty", "Chưa có lượt gọi AI nào được ghi nhận."),
                    FontSize = 12,
                    Foreground = _theme.TextSecondary,
                });
                return;
            }
            foreach (var entry in recent)
            {
                logList.Children.Add(new TextBlock
                {
                    Text = $"{entry.TimestampUtc.ToLocalTime():dd/MM HH:mm} · {entry.Model} · {entry.PromptTokens}+{entry.CompletionTokens} tok · ${entry.EstimatedUsd:0.0000} · {entry.ActionSummary}",
                    FontSize = 11.5,
                    Foreground = _theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
        }
        RefreshCallLogs();

        var clearLogBtn = AiIconButton(
            AiLoc("Ai.ClearLog", "Xóa nhật ký gọi AI"),
            "\uE74D",
            () =>
            {
                AiConfig.ClearCallLogs();
                RefreshCallLogs();
                RefreshBudgetBar();
            }
        );

        var logStack = new StackPanel { Spacing = 8 };
        logStack.Children.Add(new TextBlock
        {
            Text = AiLoc("Ai.SectionLogs", "5. Nhật ký sử dụng AI (không lưu API Key)"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13.5,
        });
        logStack.Children.Add(new ScrollViewer
        {
            MaxHeight = 140,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = logList,
        });
        logStack.Children.Add(clearLogBtn);
        host.Children.Add(DialogSectionCard(logStack));
    }
}
