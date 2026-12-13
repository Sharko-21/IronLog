using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IronLog.Core;
namespace IronLog.Desktop;

internal sealed record Option(string Id,string Name){public override string ToString()=>Name;}
internal static class Ui
{
    static readonly DependencyProperty WidthWeight=DependencyProperty.RegisterAttached("WidthWeight",typeof(double),typeof(Ui),new PropertyMetadata(0d));
    internal static Brush Brush(string key)=>(Brush)Application.Current.FindResource(key);
    internal static TextBlock Text(string text="",double size=14,string tone="Ink",bool bold=false)
    {
        var t=new TextBlock{Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        t.SetResourceReference(TextBlock.ForegroundProperty,tone);return t;
    }
    internal static Button Button(string label,Action action,bool primary=false)
    {
        var b=new Button{Content=label,Style=(Style)Application.Current.FindResource(primary?"Primary":"Action")};b.Click+=(_,_)=>action();return b;
    }
    internal static TextBox Box(string text="",bool multi=false)
    {
        return new(){Text=text,MinWidth=56,MinHeight=32,Padding=new(6,3,6,3),VerticalContentAlignment=multi?VerticalAlignment.Top:VerticalAlignment.Center,
            AcceptsReturn=multi,TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden};
    }
    internal static ComboBox Combo(IEnumerable choices,object? selected=null)
    {
        var cb=new ComboBox{ItemsSource=choices,MinWidth=88,MinHeight=32,MaxDropDownHeight=330,IsTextSearchEnabled=true};
        if(selected==null)cb.SelectedIndex=0;else cb.SelectedItem=selected;return cb;
    }
    internal static ComboBox Options(IEnumerable<Option> choices,string? selected=null)
    {
        var cb=Combo(choices.ToList());cb.DisplayMemberPath="Name";cb.SelectedValuePath="Id";
        if(selected!=null)cb.SelectedValue=selected;return cb;
    }
    internal static string Pick(ComboBox cb)=>(cb.SelectedItem as Option)?.Id??"";
    internal static void Field(Panel stack,string label,FrameworkElement input)
    {
        var t=Text(label,12,"Muted",true);t.Margin=new(0,6,0,4);stack.Children.Add(t);input.Margin=new(0,0,0,5);stack.Children.Add(input);
    }
    internal static Border Card(UIElement child,double pad=15)
    {
        var b=new Border{Child=child,Padding=new(pad),CornerRadius=new(9),BorderThickness=new(1)};
        b.SetResourceReference(Border.BackgroundProperty,"Panel");b.SetResourceReference(Border.BorderBrushProperty,"Edge");return b;
    }
    internal static ListBox RecordList(IEnumerable source,string template)
    {
        var list=new ListBox{ItemsSource=source,ItemTemplate=(DataTemplate)Application.Current.FindResource(template),
            ItemContainerStyle=(Style)Application.Current.FindResource("JournalItem"),BorderThickness=new(0),Padding=new(0)};
        list.SetResourceReference(Control.BackgroundProperty,"Panel");
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        return list;
    }
    internal static StackPanel SectionTitle(string title,string? subtitle=null)
    {
        var heading=Stack(Text(title,19,"Ink",true));
        if(!string.IsNullOrWhiteSpace(subtitle))
        {
            var note=Text(subtitle,13,"Muted");note.Margin=new(0,4,0,0);heading.Children.Add(note);
        }
        heading.Margin=new(0,0,0,12);return heading;
    }
    internal static Border EmptyPanel(string title,string description)
    {
        var content=SectionTitle(title,description);content.VerticalAlignment=VerticalAlignment.Center;
        content.HorizontalAlignment=HorizontalAlignment.Center;content.Margin=new(16);
        return Card(content,12);
    }
    internal static DataGrid Grid(IEnumerable source,params (string title,string key,double width)[] columns)
    {
        var g=new DataGrid{ItemsSource=source,AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,CanUserDeleteRows=false,
            EnableRowVirtualization=true,EnableColumnVirtualization=true,SelectionMode=DataGridSelectionMode.Single,
            SelectionUnit=DataGridSelectionUnit.FullRow,CanUserReorderColumns=true,MinHeight=48};
        foreach(var col in columns)g.Columns.Add(Column(col.title,col.key,col.width));
        void FitColumns()
        {
            double width=g.ActualWidth;
            if(width<=40)return;
            var flexible=g.Columns.Where(c=>(double)c.GetValue(WidthWeight)>0).ToList();
            if(flexible.Count==0)return;
            var fixedWidth=g.Columns.Except(flexible).Sum(c=>c.Width.IsAbsolute?c.Width.Value:c.ActualWidth);
            var available=Math.Max(0,width-fixedWidth-SystemParameters.VerticalScrollBarWidth-4);
            double totalWeight=flexible.Sum(c=>(double)c.GetValue(WidthWeight));
            foreach(var c in flexible)
                c.Width=new DataGridLength(Math.Max(c.MinWidth,Math.Floor(available*(double)c.GetValue(WidthWeight)/totalWeight)));
        }
        g.SizeChanged+=(_,_)=>FitColumns();g.Loaded+=(_,_)=>FitColumns();
        return g;
    }
    internal static DataGridTextColumn Column(string label,string path,double width)
    {
        var style=new Style(typeof(TextBlock));style.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(7,0,4,0)));
        style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center));style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
        var column=new DataGridTextColumn{Header=label,Binding=new Binding(path){UpdateSourceTrigger=UpdateSourceTrigger.LostFocus},ElementStyle=style,
            Width=width<0?new DataGridLength(-width,DataGridLengthUnitType.Star):new DataGridLength(width),MinWidth=35};
        if(width<0)column.SetValue(WidthWeight,-width);
        return column;
    }
    internal static Grid Split(UIElement first,UIElement second,double a=1,double b=1)
    {
        var g=new Grid();g.ColumnDefinitions.Add(new(){Width=new(a,GridUnitType.Star)});g.ColumnDefinitions.Add(new(){Width=new(14)});
        g.ColumnDefinitions.Add(new(){Width=new(b,GridUnitType.Star)});g.Children.Add(first);System.Windows.Controls.Grid.SetColumn(second,2);g.Children.Add(second);return g;
    }
    internal static DockPanel Below(UIElement head,UIElement main)
    {
        var dock=new DockPanel();DockPanel.SetDock(head,Dock.Top);dock.Children.Add(head);dock.Children.Add(main);return dock;
    }
    internal static StackPanel Stack(params UIElement[] children){var s=new StackPanel();foreach(var c in children)s.Children.Add(c);return s;}
    internal static WrapPanel Bar(params UIElement[] children){var bar=new WrapPanel();foreach(var c in children)bar.Children.Add(c);return bar;}
    internal static ScrollViewer Scroll(UIElement content)=>new(){Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    internal static string F(double? n)=>n?.ToString("0.##",CultureInfo.GetCultureInfo("ru-RU"))??"—";
    internal static string Date(string s)=>DateOnly.TryParse(s,out var d)?d.ToString("dd.MM.yyyy"):"Без даты";
    internal static double? Number(TextBox b)
    {
        var s=b.Text.Trim().Replace(',','.');if(s.Length==0)return null;
        return double.TryParse(s,NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,Format.Inv,out var d) && double.IsFinite(d)
            ?d:throw new InvalidDataException("Проверьте число. "+b.Text);
    }
    internal static int? Integer(TextBox b){var n=Number(b);if(n==null)return null;if(n!=Math.Truncate(n.Value)||n>int.MaxValue||n<int.MinValue)throw new InvalidDataException("Введите целое число.");return (int)n;}
}
internal sealed class Form : Window
{
    internal StackPanel Fields {get;}=new();
    internal DockPanel Layout {get;}=new(){Margin=new(20)};
    internal WrapPanel Buttons {get;}=new(){HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,12,0,0)};
    internal Form(Window owner,string title,double width=465,double height=560)
    {
        Owner=owner;Title=title;Width=width;Height=height;MinWidth=350;MinHeight=260;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        FontFamily=owner.FontFamily;FontSize=14;SetResourceReference(BackgroundProperty,"Page");SetResourceReference(ForegroundProperty,"Ink");
        Content=Layout;DockPanel.SetDock(Buttons,Dock.Bottom);Layout.Children.Add(Buttons);
        var heading=Ui.Text(title,21,"Ink",true);heading.Margin=new(0,0,0,12);DockPanel.SetDock(heading,Dock.Top);Layout.Children.Add(heading);
    }
    internal bool Ask(Action? validate=null,string accept="Сохранить",UIElement? custom=null)
    {
        var cancel=Ui.Button("Отмена",()=>DialogResult=false);cancel.IsCancel=true;Buttons.Children.Add(cancel);
        var ok=Ui.Button(accept,()=>{
            try{validate?.Invoke();DialogResult=true;}catch(Exception ex){MessageBox.Show(this,ex.Message,"Проверьте данные",MessageBoxButton.OK,MessageBoxImage.Warning);}
        },true);ok.IsDefault=true;Buttons.Children.Add(ok);Layout.Children.Add(custom??Ui.Scroll(Fields));
        return ShowDialog()==true;
    }
    internal TextBox Input(string label,string value="",bool multi=false)
    {var t=Ui.Box(value,multi);if(multi)t.Height=72;Ui.Field(Fields,label,t);return t;}
    internal ComboBox Choose(string label,IEnumerable<Option> choices,string? id=null)
    {var c=Ui.Options(choices,id);Ui.Field(Fields,label,c);return c;}
}
