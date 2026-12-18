using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Controls;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// One open shell tab. The page instance is kept alive while the tab exists so
/// switching back to it restores filters, scroll position and unsaved input.
/// </summary>
public sealed class ShellTab : INotifyPropertyChanged
{
    private bool _isActive;

    public ShellTab(string key, string title, string subtitle, UserControl page)
    {
        Key = key;
        Title = title;
        Subtitle = subtitle;
        Page = page;
    }

    public string Key { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public UserControl Page { get; }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
