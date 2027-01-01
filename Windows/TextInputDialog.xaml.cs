// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Windows;
using System.Windows.Input;

namespace CrosshairOverlay.Windows;

public partial class TextInputDialog : Window
{
    public string InputText { get; private set; } = string.Empty;

    public TextInputDialog(string title, string hint, string initialText = "")
    {
        InitializeComponent();
        TitleText.Text = title;
        HintText.Text = hint;
        InputBox.Text = initialText ?? string.Empty;
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                DialogResult = false;
            }
        };
    }

    private void RootBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch (InvalidOperationException) { /* button released too quickly */ }
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var text = InputBox.Text.Trim();
        if (text.Length == 0)
        {
            ErrorText.Text = "名称不能为空。";
            ErrorText.Visibility = Visibility.Visible;
            InputBox.Focus();
            return;
        }
        InputText = text;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
