using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using A=System.Windows.HorizontalAlignment;

namespace Spira;

internal partial class Shell {
    internal sealed partial class ChatWindow {
        const string TaskHelp="Функция пока не готова. Отправка заявок в Helpdesk появится позже.";
        const string DiagnosticHelp="Сведения о компьютере помогут ИТ-специалисту найти причину неполадки. Перед отправкой вы сможете проверить данные.";

        // Move only the highlight. Text and hit targets remain still throughout the cycle.
        static void Illuminate(Border surface, bool task) {
            var baseColor=task?Palette.Pair("#E2F6F2","#123B43"):Palette.Pair("#ECE9FF","#213866");
            var tint=task?Palette.Pair("#A3E5D9","#195963"):Palette.Pair("#C9C0FF","#3C5497");
            var shine=task?Palette.Pair("#F3FFFE","#256572"):Palette.Pair("#FCFAFF","#4961A2");
            var shift=new TranslateTransform(-1,0);
            var brush=new LinearGradientBrush {
                StartPoint=new Point(0,.05),EndPoint=new Point(1,.95),RelativeTransform=shift
            };
            brush.GradientStops.Add(new(baseColor.Color,.15));
            brush.GradientStops.Add(new(tint.Color,.4));
            brush.GradientStops.Add(new(shine.Color,.5));
            brush.GradientStops.Add(new(tint.Color,.6));
            brush.GradientStops.Add(new(baseColor.Color,.85));
            surface.Background=brush;
            void Update() {
                if(!surface.IsVisible || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) {
                    shift.BeginAnimation(TranslateTransform.XProperty,null);
                    return;
                }
                var start=task?1.65:.55;
                var motion=new DoubleAnimationUsingKeyFrames {
                    Duration=TimeSpan.FromSeconds(8),RepeatBehavior=RepeatBehavior.Forever
                };
                motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(start))));
                motion.KeyFrames.Add(new LinearDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(start+2.35))));
                shift.BeginAnimation(TranslateTransform.XProperty,motion);
            }
            surface.IsVisibleChanged+=(_,_)=>Update();
        }

        static Button ChatAction(string title,string icon,string help,Action? command) {
            bool future=command==null;
            var ink=future?Palette.Pair("#086457","#ACFFEA"):Palette.Pair("#4735B5","#E0E9FF");
            var label=Row(Glyph(icon,ink,15),Gap(Text(title,12,ink,true),6));
            label.HorizontalAlignment=A.Center;
            var surface=Box(label,8,null,9);
            Illuminate(surface,future);
            var tip=new ToolTip {
                Content=Text(help,13,Palette.Text,false,true),MaxWidth=290,Padding=new Thickness(12,9,12,9),
                Background=Palette.Paper,BorderBrush=Palette.Edge,Placement=PlacementMode.Top,VerticalOffset=-4
            };
            // The future Helpdesk button is informational. It has no reference to a chat
            // queue, a diagnostic export or a mail transport, even on keyboard activation.
            int generation=0;
            async void Explain() {
                int token=++generation;
                tip.IsOpen=true;
                await Task.Delay(4800);
                if(token==generation)tip.IsOpen=false;
            }
            var button=Click(surface,command??Explain);
            button.ToolTip=tip;
            tip.PlacementTarget=button;
            ToolTipService.SetInitialShowDelay(button,180);
            ToolTipService.SetShowDuration(button,10000);
            AutomationProperties.SetName(button,title);
            AutomationProperties.SetHelpText(button,help);
            button.Unloaded+=(_,_)=>{generation++;tip.IsOpen=false;};
            return button;
        }

        FrameworkElement ChatActions(){
            var diag=ChatAction("Прикрепить диагностику","\uE9D9",DiagnosticHelp,Diagnostic);
            var task=ChatAction("Создать задачу","\uE823",TaskHelp,null);
            var fileText=Text("Файл до 10 МБ",12,Palette.Sub,true);
            var paper=Click(Box(Row(Glyph("\uE723",Palette.Sub,15),Gap(fileText,5)),6,Palette.Paper,7),
                Pick,"Прикрепить файл до 10 МБ или вставить снимок из буфера обмена");
            paper.HorizontalAlignment=A.Left;
            // Keep the two actions side by side even at the minimum chat width.
            var tools=Split(paper,Row(diag,Gap(task,6)));
            tools.SizeChanged+=(_,_)=>{
                var room=tools.ColumnDefinitions[0].ActualWidth;
                fileText.Text=room>=115?"Файл до 10 МБ":"Файл";
                fileText.Visibility=room>=65?Visibility.Visible:Visibility.Collapsed;
            };
            return tools;
        }
    }
}
