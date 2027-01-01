using System.ComponentModel;
using System.Runtime.CompilerServices;
using HydrogenPlayer.Helpers;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace HydrogenPlayer.Models;

public sealed class AccentSwatch : INotifyPropertyChanged
{
    private bool _isSelected;

    public AccentSwatch(string hex)
    {
        Hex = hex.ToUpperInvariant();
        var color = AccentColorHelper.Parse(Hex, Color.FromArgb(255, 0, 120, 212));
        Brush = new SolidColorBrush(color);
        CheckBrush = new SolidColorBrush(color.R * 0.299 + color.G * 0.587 + color.B * 0.114 > 160
            ? Color.FromArgb(255, 0, 0, 0)
            : Color.FromArgb(255, 255, 255, 255));
    }

    public string Hex { get; }
    public Brush Brush { get; }
    public Brush CheckBrush { get; }
    public string CheckGlyph => IsSelected ? AppIcons.Checkmark : string.Empty;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CheckGlyph));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
