using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static Spira.Palette;
using A=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;

namespace Spira;

internal partial class Shell {
    internal sealed partial class ChatWindow {
        Popup? reactions;
        void ChooseReaction(ChatItem item,string symbol){
            if(reactions!=null)reactions.IsOpen=false;
            if(disposed||listing||selected!=item.Peer)return;
            try {
                client.React(item,symbol);
                FillFeed(false);
            }catch(Exception e){Problem(e);}
        }
        FrameworkElement ReactionChoices(ChatItem item){
            var row=Row();
            foreach(var (symbol,name) in ReactionSet.All) {
                bool chosen=item.OwnReaction==symbol;
                var icon=ReactionIcons.Icon(symbol,23);
                var tile=Box(icon,6,chosen?Soft:Paper,10);
                tile.BorderThickness=new Thickness(1);
                tile.BorderBrush=chosen?Main:Brushes.Transparent;
                var button=Click(tile,()=>ChooseReaction(item,symbol),(chosen?"Снять реакцию · ":"")+name);
                AutomationProperties.SetAutomationId(button,"reaction-"+symbol);
                button.MouseEnter+=(_,_)=>{tile.Background=Soft;tile.Opacity=1;};
                button.MouseLeave+=(_,_)=>tile.Background=chosen?Soft:Paper;
                ToolTipService.SetInitialShowDelay(button,260);
                row.Children.Add(button);
            }
            var panel=Box(row,5,Paper,15);
            panel.BorderBrush=Edge;panel.BorderThickness=new Thickness(1);
            KeyboardNavigation.SetTabNavigation(panel,KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(panel,KeyboardNavigationMode.Cycle);
            return panel;
        }
        void PickReaction(ChatItem item,FrameworkElement button) {
            if(reactions!=null)reactions.IsOpen=false;
            var panel=ReactionChoices(item);
            panel.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            double width=panel.DesiredSize.Width;
            double x=button.TranslatePoint(new Point(),this).X;
            double center=x+(button.ActualWidth-width)/2;
            double position=Math.Clamp(center,12,Math.Max(12,((FrameworkElement)Content).ActualWidth-width-12));
            var menu=new Popup{AllowsTransparency=true,StaysOpen=false,PlacementTarget=button,
                Placement=PlacementMode.Top,HorizontalOffset=position-x,VerticalOffset=-4,Child=panel,
                PopupAnimation=SystemParameters.ClientAreaAnimation?PopupAnimation.Fade:PopupAnimation.None};
            reactions=menu;
            void Detach(object sender,RoutedEventArgs e)=>menu.IsOpen=false;
            button.Unloaded+=Detach;
            menu.Closed+=(_,_)=>{
                button.Unloaded-=Detach;
                if(reactions==menu)reactions=null;
            };
            panel.PreviewKeyDown+=(_,e)=>{
                if(e.Key==Key.Escape){menu.IsOpen=false;button.Focus();e.Handled=true;}
            };
            var keyboard=button.IsKeyboardFocused&&!button.IsMouseOver;
            menu.Opened+=(_,_)=>{if(keyboard)panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));};
            menu.IsOpen=true;
        }
        FrameworkElement ReactionBar(ChatItem item,Border? bubble=null) {
            var bar=Row();
            string hint=item.OwnReaction==""?"Поставить реакцию":"Изменить или снять реакцию";
            var icon=Glyph("\uE899",Sub,15);icon.HorizontalAlignment=A.Center;
            var face=Box(icon,0,Brushes.Transparent,7);
            face.Width=24;face.Height=21;
            Button open=null!;
            open=Click(face,()=>PickReaction(item,open),hint);
            if(bubble!=null)bubble.PreviewMouseRightButtonUp+=(_,e)=>{
                if(Keyboard.FocusedElement is TextBox {SelectionLength:>0} field&&bubble.IsAncestorOf(field))return;
                e.Handled=true;
                PickReaction(item,open);
            };
            AutomationProperties.SetAutomationId(open,"reactions-"+item.Id.ToString("N"));
            open.MouseEnter+=(_,_)=>face.Background=Bg;
            open.MouseLeave+=(_,_)=>face.Background=Brushes.Transparent;
            bar.Children.Add(open);
            foreach(string symbol in new[]{item.OwnReaction,item.PeerReaction}.Distinct().Where(ReactionSet.Valid)) {
                bool own=symbol==item.OwnReaction, both=own&&symbol==item.PeerReaction;
                var content=Row(ReactionIcons.Icon(symbol,16));
                if(both)content.Children.Add(Gap(Text("2",11,Main,true),3));
                var chip=Box(content,0,own?Pair("#E3E1FF","#28477B"):Bg,10);
                chip.Padding=new Thickness(5,2,5,2);
                chip.BorderBrush=own?Pair("#AB9FFF","#6793DA"):Edge;
                chip.BorderThickness=new Thickness(1);
                var who=both?"Вы и "+Person?.Name:own?"Вы":Person?.Name;
                var title=ReactionSet.Describe(symbol)+" · "+who+(own?"\nНажмите, чтобы снять реакцию.":"\nНажмите, чтобы поддержать.");
                bar.Children.Add(Gap(Click(chip,()=>ChooseReaction(item,symbol),title),3));
            }
            if(item.ReactionPending) {
                var wait=Glyph("\uE823",Sub,11);
                wait.ToolTip="Реакция ожидает доставки. Оба участника должны использовать Spira 0.3.2 или новее.";
                bar.Children.Add(Gap(wait,4));
            }
            return bar;
        }
        FrameworkElement MessageFooter(ChatItem item,StackPanel stamp,Border bubble) {
            var actions=ReactionBar(item,bubble);
            var panel=new WrapPanel{HorizontalAlignment=A.Right,VerticalAlignment=V.Center};
            panel.Children.Add(Gap(actions,0,0,9));
            stamp.VerticalAlignment=V.Center;stamp.MinHeight=21;
            panel.Children.Add(stamp);
            return panel;
        }
    }
}
