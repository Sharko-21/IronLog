using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace IronLog.Desktop;

public partial class MainWindow
{
    sealed class InsertionLine(ListBoxItem row,Brush brush):Adorner(row)
    {
        public bool After {get;set;}
        protected override void OnRender(DrawingContext dc)
        {
            double top=After?Math.Max(0,ActualHeight-2):0;
            dc.DrawRectangle(brush,null,new Rect(0,top,ActualWidth,2));
        }
    }

    void EnableWorkoutReorder(ListBox list,string workout)
    {
        string format="IronLog.WorkoutItem."+workout;
        Point origin=default;
        ExerciseStep? candidate=null;
        ScrollViewer? scroll=null;
        string? previousSelection=null;
        InsertionLine? line=null;
        AdornerLayer? layer=null;
        long lastScroll=0;
        list.AllowDrop=true;
        list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>
        {
            if(e.OriginalSource is ScrollViewer viewer)scroll=viewer;
        }));

        void ClearLine()
        {
            if(line!=null)layer?.Remove(line);
            line=null;layer=null;
        }

        void Mark(ListBoxItem row,bool after)
        {
            if(line?.AdornedElement!=row)
            {
                ClearLine();
                layer=AdornerLayer.GetAdornerLayer(row);
                if(layer==null)return;
                line=new InsertionLine(row,(Brush)list.FindResource("Accent")){IsHitTestVisible=false};
                layer.Add(line);
            }
            line!.After=after;line.InvalidateVisual();
        }

        list.PreviewMouseLeftButtonDown+=(_,e)=>
        {
            var row=e.OriginalSource is DependencyObject source?ItemsControl.ContainerFromElement(list,source) as ListBoxItem:null;
            candidate=e.ClickCount==1&&list.Items.Count>1?row?.Content as ExerciseStep:null;
            previousSelection=activeItem;
            origin=e.GetPosition(list);
        };
        list.PreviewMouseLeftButtonUp+=(_,_)=>candidate=null;
        list.PreviewMouseMove+=(_,e)=>
        {
            if(e.LeftButton!=MouseButtonState.Pressed){candidate=null;return;}
            if(candidate==null)return;
            var distance=e.GetPosition(list)-origin;
            if(Math.Abs(distance.X)<SystemParameters.MinimumHorizontalDragDistance&&
               Math.Abs(distance.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            var dragged=candidate;candidate=null;e.Handled=true;
            try
            {
                DragDrop.DoDragDrop(list,new DataObject(format,dragged.Data.Str("id")),DragDropEffects.Move);
            }
            finally{ClearLine();}
        };

        (ListBoxItem Row,bool After)? Target(DragEventArgs e)
        {
            if(!e.Data.GetDataPresent(format,false))return null;
            var point=e.GetPosition(list);
            var hit=list.InputHitTest(point) as DependencyObject;
            if(hit==null)return null;
            if(ItemsControl.ContainerFromElement(list,hit) is ListBoxItem row)
                return (row,e.GetPosition(row).Y>=row.ActualHeight/2);
            if(list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count-1) is ListBoxItem last&&
                point.Y>=last.TranslatePoint(new Point(0,last.ActualHeight),list).Y)return (last,true);
            return null;
        }

        list.PreviewDragOver+=(_,e)=>
        {
            e.Handled=true;e.Effects=DragDropEffects.None;
            if(scroll!=null&&e.Data.GetDataPresent(format,false)&&
               Environment.TickCount64-lastScroll>110)
            {
                double y=e.GetPosition(list).Y;
                if(y<18)scroll.LineUp();
                else if(y>list.ActualHeight-18)scroll.LineDown();
                lastScroll=Environment.TickCount64;
            }
            if(Target(e) is not {} target){ClearLine();return;}
            e.Effects=DragDropEffects.Move;Mark(target.Row,target.After);
        };
        list.DragLeave+=(_,_)=>ClearLine();
        list.PreviewDrop+=(_,e)=>
        {
            e.Handled=true;e.Effects=DragDropEffects.None;ClearLine();
            if(Target(e) is not {} target||target.Row.Content is not ExerciseStep anchor||e.Data.GetData(format,false) is not string item)return;
            if(!list.Items.Cast<ExerciseStep>().Any(step=>step.Data.Str("id")==item))return;
            e.Effects=DragDropEffects.Move;
            if(item==anchor.Data.Str("id"))return;
            Run(async()=>
            {
                store.MoveWorkoutItem(workout,item,anchor.Data.Str("id"),target.After);
                activeItem=previousSelection??activeItem??item;
                await ShowPage("Тренировка");
                Status.Text="Порядок упражнений сохранён.";
            });
        };
    }
}
