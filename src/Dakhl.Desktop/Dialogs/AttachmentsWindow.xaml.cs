using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;
using Microsoft.Win32;

namespace Dakhl.Desktop.Dialogs;

public partial class AttachmentsWindow : Window
{
    private readonly string _ownerType;
    private readonly int _ownerId;
    private readonly string _title;
    private List<Attachment> _items = new();

    public AttachmentsWindow(string ownerType, int ownerId, string title)
    {
        InitializeComponent();
        _ownerType = ownerType;
        _ownerId = ownerId;
        _title = title;
        SubtitleText.Text = FaText.Digits(title);
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _items = await AppServices.Attachments.GetAsync(_ownerType, _ownerId);
        ItemsGrid.ItemsSource = _items;
        CountText.Text = UiFormat.Number(_items.Count) + " فایل پیوست";
        EmptyPanel.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ItemsGrid.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "همه فایل‌ها|*.*",
            Title = "انتخاب فایل پیوست",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;

        var saved = 0;
        string? firstError = null;
        foreach (var file in dialog.FileNames)
        {
            var result = await AppServices.Attachments.AddAsync(_ownerType, _ownerId, file);
            if (result.Success) saved++;
            else firstError ??= result.Error;
        }

        await LoadAsync();
        if (saved > 0) UiMessage.Info($"{UiFormat.Number(saved)} فایل پیوست شد.", "پیوست‌ها");
        if (firstError is not null) UiMessage.Error(firstError);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var item = _items.FirstOrDefault(x => x.Id == id);
        if (item is null) return;
        try
        {
            if (!File.Exists(item.StoredPath))
            {
                UiMessage.Error("فایل پیوست روی دیسک یافت نشد.");
                return;
            }
            Process.Start(new ProcessStartInfo(item.StoredPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            UiMessage.Error("بازکردن فایل ناموفق بود:\n" + ex.Message);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var item = _items.FirstOrDefault(x => x.Id == id);
        if (item is null) return;
        if (!UiMessage.Confirm($"فایل «{item.FileName}» حذف شود؟")) return;

        var result = await AppServices.Attachments.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف پیوست ناموفق بود.");
            return;
        }
        await LoadAsync();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
