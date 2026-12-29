using HydrogenPlayer.Helpers;
using HydrogenPlayer.Plugins;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace HydrogenPlayer.Views;

public sealed partial class PluginsPage
{
    private Elements? _shown;

    private static string NameOf(Elements elements) => Loc.Get(elements switch
    {
        Elements.None => "Lab_Hydrogen",
        Elements.Oxygen => "Lab_Water",
        Elements.Carbon => "Lab_Methane",
        Elements.Nitrogen => "Lab_Ammonia",
        Elements.Oxygen | Elements.Carbon => "Lab_Methanol",
        Elements.Oxygen | Elements.Nitrogen => "Lab_Hydroxylamine",
        Elements.Carbon | Elements.Nitrogen => "Lab_Methylamine",
        Elements.Oxygen | Elements.Carbon | Elements.Nitrogen => "Lab_Glycine",
        _ => throw new ArgumentOutOfRangeException(nameof(elements))
    });

    private void UpdateLab(int activeCount)
    {
        var current = Host.ActiveElements();
        var name = NameOf(current);
        Formula.Text = current.Formula();
        CompoundName.Text = name + "  ·  " + Loc.Format("Lab_Active", activeCount);
        AutomationProperties.SetName(Lab, $"{Loc.Get("Lab_Title")}  {Formula.Text}  {CompoundName.Text}");
        ToolTipService.SetToolTip(Lab, Loc.Get("Lab_Guide"));
        if (_shown == current) return;
        DrawMolecule(current);
        if (_shown.HasValue)
        {
            Motion.Reveal(Formula, 6, 230);
            Motion.Reveal(Diagram, 10, 320);
        }
        _shown = current;
    }

    private void UpdatePrediction(PluginViewItem item)
    {
        var removing = item.Installed?.IsLoaded == true;
        var next = removing ? Host.ActiveElements(item.Manifest.Id) : Host.ActiveElements() | item.Element;
        Prediction.Text = next == _shown || item.Installed?.IsEnabled == true && !removing
            ? string.Empty
            : Loc.Format(removing ? "Lab_AfterDisable" : "Lab_AfterEnable", next.Formula(), NameOf(next));
    }

    private void Guide_Opening(object sender, object args)
    {
        GuideRows.Children.Clear();
        var current = Host.ActiveElements();
        foreach (var elements in PluginChemistry.Combinations)
        {
            var row = new Grid { Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var formula = new TextBlock { Text = elements.Formula(), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var name = new TextBlock { Text = NameOf(elements) };
            Grid.SetColumn(name, 1);
            row.Children.Add(formula);
            row.Children.Add(name);
            if (elements == current)
            {
                // A flyout can use a different theme from Application.Current.
                // Tint its surface and inherit its own foreground in both modes.
                row.Background = new SolidColorBrush(Color.FromArgb(42, 83, 155, 238));
                var marker = new TextBlock
                {
                    Text = Loc.Get("Lab_Current"), FontSize = 12,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(marker, 2);
                row.Children.Add(marker);
            }
            GuideRows.Children.Add(row);
        }
    }

    // Coordinates in a 148 x 120 logical canvas. Each atom after the first
    // names its parent. Only the carbonyl oxygen needs a second bond.
    private readonly record struct Atom(char Symbol, int X, int Y, int Parent = -1, bool DoubleBond = false);

    private void DrawMolecule(Elements elements)
    {
        Atom[] atoms = elements switch
        {
            Elements.None => [new('H',74,60)],
            Elements.Oxygen => [new('O',74,44), new('H',30,78,0), new('H',118,78,0)],
            Elements.Carbon => [new('C',74,60), new('H',36,29,0), new('H',112,29,0), new('H',36,91,0), new('H',112,91,0)],
            Elements.Nitrogen => [new('N',74,55), new('H',74,16,0), new('H',32,84,0), new('H',116,84,0)],
            Elements.Oxygen | Elements.Carbon => [
                new('C',54,61), new('H',18,61,0), new('H',52,20,0), new('H',52,102,0),
                new('O',99,43,0), new('H',129,76,4)],
            Elements.Oxygen | Elements.Nitrogen => [
                new('N',49,60), new('H',22,25,0), new('H',22,95,0), new('O',96,43,0), new('H',128,76,3)],
            Elements.Carbon | Elements.Nitrogen => [
                new('C',51,60), new('H',16,60,0), new('H',49,21,0), new('H',49,99,0),
                new('N',96,60,0), new('H',127,30,4), new('H',127,90,4)],
            Elements.Carbon | Elements.Nitrogen | Elements.Oxygen => [
                new('N',30,64), new('H',13,37,0), new('H',13,90,0), new('C',65,52,0),
                new('H',56,21,3), new('H',68,88,3), new('C',101,63,3), new('O',110,25,6,true),
                new('O',110,98,6), new('H',136,81,8)],
            _ => throw new ArgumentOutOfRangeException(nameof(elements))
        };

        Diagram.Children.Clear();
        var stroke = new SolidColorBrush(Color.FromArgb(205, 177, 220, 255));
        foreach (var atom in atoms)
        {
            if (atom.Parent < 0) continue;
            var parent = atoms[atom.Parent];
            void Bond(int dx) => Diagram.Children.Add(new Line
            {
                X1 = parent.X + dx, Y1 = parent.Y, X2 = atom.X + dx, Y2 = atom.Y, Stroke = stroke,
                StrokeThickness = atom.DoubleBond ? 2 : 3
            });
            Bond(atom.DoubleBond ? -2 : 0);
            if (atom.DoubleBond) Bond(2);
        }

        foreach (var atom in atoms)
        {
            var size = atoms.Length == 1 ? 48 : (atom.Symbol == 'H' ? 22 : 31) + (atoms.Length switch
            {
                <= 3 => 6, > 6 => -3, _ => 0
            });
            var color = atom.Symbol switch
            {
                'O' => Color.FromArgb(255, 198, 170, 255),
                'C' => Color.FromArgb(255, 86, 231, 212),
                'N' => Color.FromArgb(255, 118, 191, 255),
                _ => Color.FromArgb(255, 239, 249, 255)
            };
            var disk = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2d),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromArgb(150,255,255,255)), BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = atom.Symbol.ToString(), Foreground = new SolidColorBrush(Color.FromArgb(255, 19, 39, 69)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    FontSize = size >= 44 ? 22 : size >= 30 ? 15 : 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                }
            };
            Canvas.SetLeft(disk, atom.X - size / 2d);
            Canvas.SetTop(disk, atom.Y - size / 2d);
            Diagram.Children.Add(disk);
        }
    }
}
