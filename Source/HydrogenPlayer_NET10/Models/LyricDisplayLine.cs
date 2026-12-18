using System.ComponentModel;
using System.Runtime.CompilerServices;
using HydrogenPlayer.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace HydrogenPlayer.Models;

public sealed class LyricDisplayLine : INotifyPropertyChanged
{
    private readonly PlayerSettings _settings;
    private readonly SolidColorBrush _solidBrush = new();
    private readonly SolidColorBrush _secondaryBrush = new();
    private LinearGradientBrush? _karaokeBrush;
    private GradientStop? _progressStop;
    private GradientStop? _dimStop;
    private Brush _foreground = null!;
    private bool _isCurrent;
    private double _progress;
    private int _distance;
    private bool _isPast;
    private double _fontSize;
    private double _secondaryFontSize;
    private Thickness _margin;
    private FontFamily _fontFamily = null!;
    private TextAlignment _textAlignment;
    private FontWeight _fontWeight;
    private FontWeight _currentFontWeight;
    private double _currentLineBoldOpacity;
    private double _baseTextOpacity;
    private double _opacity;
    private double _secondaryOpacity;
    private string? _translationText;
    private bool _hasTranslation;

    public LyricDisplayLine(
        string text,
        PlayerSettings settings,
        string? translation = null,
        string? romanization = null)
    {
        Text = text;
        Translation = translation;
        Romanization = romanization;
        _settings = settings;
        RefreshStyle();
    }

    public string Text { get; }
    public string? Translation { get; }
    public string? Romanization { get; }
    public string? TranslationText => _translationText;
    public bool HasTranslation => _hasTranslation;
    public bool HasRomanization => !string.IsNullOrWhiteSpace(Romanization);

    public bool IsPast
    {
        get => _isPast;
        set
        {
            if (_isPast == value)
            {
                return;
            }

            _isPast = value;
            RefreshStateStyle();
        }
    }

    public double SecondaryFontSize => _secondaryFontSize;
    public Brush SecondaryBrush => _secondaryBrush;
    public double SecondaryOpacity => _secondaryOpacity;
    public Brush Foreground => _foreground;

    public double Progress
    {
        get => _progress;
        set
        {
            var progress = Math.Clamp(value, 0, 1);
            if (Math.Abs(_progress - progress) < 0.001)
            {
                return;
            }

            _progress = progress;
            if (_progressStop is not null && _dimStop is not null)
            {
                _progressStop.Offset = progress;
                _dimStop.Offset = progress;
            }
        }
    }

    public int Distance
    {
        get => _distance;
        set
        {
            if (_distance == value)
            {
                return;
            }

            _distance = value;
            RefreshStateStyle();
        }
    }

    public double FontSize => _fontSize;
    public Thickness Margin => _margin;
    public FontFamily FontFamily => _fontFamily;
    public TextAlignment TextAlignment => _textAlignment;
    public FontWeight FontWeight => _fontWeight;
    public FontWeight CurrentFontWeight => _currentFontWeight;
    public double CurrentLineBoldOpacity => _currentLineBoldOpacity;
    public double BaseTextOpacity => _baseTextOpacity;
    public double Opacity => _opacity;

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value)
            {
                return;
            }

            _isCurrent = value;
            if (!value)
            {
                Progress = 0;
            }

            RefreshStateStyle();
        }
    }

    public void RefreshStyle()
    {
        _fontSize = Math.Clamp(_settings.LyricsFontSize, 16, 56);
        _secondaryFontSize = Math.Clamp(_fontSize * 0.62, 12, 32);
        _margin = new Thickness(
            Math.Clamp(_settings.LyricsHorizontalOffset, 0, 200),
            0,
            0,
            Math.Clamp(_settings.LyricsLineSpacing, 0, 48));
        _fontFamily = new FontFamily(_settings.LyricsFontFamily);
        _textAlignment = _settings.LyricsAlignment switch
        {
            LyricAlignment.Left => Microsoft.UI.Xaml.TextAlignment.Left,
            LyricAlignment.Right => Microsoft.UI.Xaml.TextAlignment.Right,
            _ => Microsoft.UI.Xaml.TextAlignment.Center
        };
        _translationText = _settings.LyricsShowTranslationLabel ? Loc.Format("Code_LyricDisplayLine_TranslationLabel", Translation) : Translation;
        _hasTranslation = _settings.LyricsShowTranslation && !string.IsNullOrWhiteSpace(Translation);
        RefreshStateStyle();

        OnPropertyChanged(nameof(TranslationText));
        OnPropertyChanged(nameof(HasTranslation));
        OnPropertyChanged(nameof(FontSize));
        OnPropertyChanged(nameof(SecondaryFontSize));
        OnPropertyChanged(nameof(Margin));
        OnPropertyChanged(nameof(FontFamily));
        OnPropertyChanged(nameof(TextAlignment));
    }

    private void RefreshStateStyle()
    {
        var baseWeight = (ushort)Math.Clamp(_settings.LyricsFontWeight, 100, 900);
        _fontWeight = new FontWeight(baseWeight);
        _currentFontWeight = new FontWeight((ushort)Math.Clamp(
            baseWeight + (_settings.LyricsCurrentLineScale ? 100 : 0),
            100,
            900));
        _currentLineBoldOpacity = IsCurrent && _settings.LyricsCurrentLineScale ? 1 : 0;
        _opacity = CalculateOpacity();
        _baseTextOpacity = _currentLineBoldOpacity > 0 ? 0 : _opacity;
        _secondaryOpacity = IsCurrent ? 0.78 : Math.Max(0.32, _opacity * 0.9);
        UpdateBrushes();

        OnPropertyChanged(nameof(Foreground));
        OnPropertyChanged(nameof(FontWeight));
        OnPropertyChanged(nameof(CurrentFontWeight));
        OnPropertyChanged(nameof(CurrentLineBoldOpacity));
        OnPropertyChanged(nameof(BaseTextOpacity));
        OnPropertyChanged(nameof(Opacity));
        OnPropertyChanged(nameof(SecondaryOpacity));
    }

    private double CalculateOpacity()
    {
        if (IsCurrent)
        {
            return 1;
        }

        if (!_settings.LyricsDimSurrounding)
        {
            return 0.68;
        }

        return IsPast
            ? Math.Clamp(0.38 - Distance * 0.03, 0.18, 0.38)
            : Math.Clamp(0.68 - Distance * 0.04, 0.4, 0.68);
    }

    private void UpdateBrushes()
    {
        var color = AccentColorHelper.Parse(
            _settings.LyricsFontColor,
            Color.FromArgb(255, 255, 255, 255));
        var solidColor = IsPast ? AccentColorHelper.Adjust(color, -0.35) : color;
        _solidBrush.Color = solidColor;
        _secondaryBrush.Color = AccentColorHelper.Adjust(color, -0.25);

        if (_settings.LyricsKaraoke && IsCurrent)
        {
            if (_karaokeBrush is null)
            {
                _progressStop = new GradientStop { Color = color, Offset = 0 };
                _dimStop = new GradientStop { Color = AccentColorHelper.Adjust(color, -0.05), Offset = 0 };
                _karaokeBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 0),
                    GradientStops = { _progressStop, _dimStop }
                };
            }
            else
            {
                _progressStop!.Color = color;
                _dimStop!.Color = AccentColorHelper.Adjust(color, -0.05);
            }

            _progressStop!.Offset = Progress;
            _dimStop!.Offset = Progress;
            _foreground = _karaokeBrush;
        }
        else
        {
            _foreground = _solidBrush;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
