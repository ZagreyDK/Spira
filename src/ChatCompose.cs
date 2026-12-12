using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Spira.Palette;
using A=System.Windows.HorizontalAlignment;
using Path=System.IO.Path;

namespace Spira;

internal partial class Shell {
    internal sealed partial class ChatWindow {
        static string SizeLabel(int n)=>n<1024?n+" Б":n<1048576?$"{n/1024d:N1} КБ":$"{n/1048576d:N1} МБ";
        void Problem(Exception e)=>MessageBox.Show(this,e.Message,"Spira · Сообщения",MessageBoxButton.OK,MessageBoxImage.Information);
        FrameworkElement FileRow(ChatItem item) {
            var label=Text(item.Name,13,Main,true,true);
            var actions=Row(Button("Сохранить…",()=>SaveFile(item),true,true));
            if(ChatAttachment.ImageName(item.Name)||item.Name.StartsWith("Spira-Report-",StringComparison.Ordinal)&&item.Name.EndsWith(".txt",StringComparison.OrdinalIgnoreCase))
                actions.Children.Add(Gap(Button("Просмотр",()=>ViewFile(item),false,true),5));
            return Gap(Box(Col(Split(label,Gap(Text(SizeLabel(item.Size),12,Sub),8)),Gap(actions,0,6)),9,Bg,9),0,5);
        }
        void SaveFile(ChatItem item) {
            try{
                var dialog=new SaveFileDialog{FileName=Path.GetFileName(item.Name),Title="Сохранить вложение",AddExtension=false,OverwritePrompt=true,Filter="Все файлы|*.*"};
                if(dialog.ShowDialog(this)!=true)return;
                var data=client.Log.FileData(item)??throw new IOException("Файл удалён.");
                File.WriteAllBytes(dialog.FileName,data);
                if(!item.Mine){
                    try{File.WriteAllText(dialog.FileName+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");}
                    catch(IOException){}
                    catch(UnauthorizedAccessException){}
                }
            }catch(Exception e){Problem(e);}
        }
        void ViewFile(ChatItem item) {
            try {
                var data=client.Log.FileData(item)??throw new IOException("Вложение недоступно.");
                bool picture=ChatAttachment.ImageName(item.Name);
                Preview(new(item.Name,data,picture?ChatAttachment.Thumb(data,1500):null,false,
                    !picture&&data.Length<100000?Encoding.UTF8.GetString(data):null),false);
            } catch(Exception e){Problem(e);}
        }
        bool Preview(ChatAttachment a,bool confirm) {
            if(a.Preview==null&&a.Report==null)throw new InvalidDataException("Предпросмотр недоступен. Сохраните файл для просмотра.");
            var dialog=new Window{Owner=this,Title=a.Report!=null?"Состав диагностики":"Просмотр изображения",
                Width=Math.Min(720,SystemParameters.WorkArea.Width),Height=Math.Min(600,SystemParameters.WorkArea.Height),
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Bg,Icon=Icon,FontFamily=FontFamily};
            var panel=new DockPanel{Margin=new Thickness(18)};
            var title=Gap(Col(Text(a.Name,17,null,true,true),Gap(Info(confirm?"Получатель — "+Person?.Name+"   ·   "+SizeLabel(a.Bytes.Length):SizeLabel(a.Bytes.Length)),0,5)),0,0,0,12);
            DockPanel.SetDock(title,Dock.Top);panel.Children.Add(title);
            var row=Row(Button(confirm?"Отмена":"Закрыть",()=>dialog.DialogResult=false));
            if(confirm)row.Children.Add(Gap(Button("Прикрепить",()=>dialog.DialogResult=true,true),10));
            row.HorizontalAlignment=A.Right;row.Margin=Insets(0,12);
            DockPanel.SetDock(row,Dock.Bottom);panel.Children.Add(row);
            FrameworkElement view=a.Report!=null?
                new TextBox{Text=a.Report,TextWrapping=TextWrapping.Wrap,FontSize=14,IsReadOnly=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    Foreground=Palette.Text,Background=Paper,BorderThickness=new Thickness(0)}:
                new Image{Source=a.Preview,Stretch=Stretch.Uniform};
            panel.Children.Add(Box(view,14));dialog.Content=panel;
            return dialog.ShowDialog()==true;
        }
        FrameworkElement Compose(Contact peer) {
            var existing=drafts.GetValueOrDefault(peer.Id);
            file=existing.file;
            draft=Input("Сообщение. Enter — отправить, Shift+Enter — новая строка.");
            draft.MaxLength=8000;draft.MinHeight=36;draft.MaxHeight=88;draft.TextWrapping=TextWrapping.Wrap;
            draft.AcceptsReturn=true;draft.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;draft.Text=existing.body??"";
            draft.PreviewKeyDown+=(_,e)=>{
                if(e.Key==Key.Enter&&!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){e.Handled=true;Send();}
                if(e.Key==Key.V&&Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){
                    try{
                        if(Clipboard.ContainsFileDropList()){
                            e.Handled=true;var paths=Clipboard.GetFileDropList();
                            if(paths.Count!=1)throw new InvalidDataException("Прикрепляйте файлы по одному.");
                            Attach(()=>ChatAttachment.Load(paths[0]!));
                        }else if(Clipboard.ContainsImage()){
                            e.Handled=true;var img=Clipboard.GetImage();
                            if(img==null)return;
                            img.Freeze();
                            Attach(()=>ChatAttachment.Encode(img,"Снимок-"+DateTime.Now.ToString("HHmmss")+".png"));
                        }
                    }catch(Exception ex){Problem(ex);}
                }
            };
            var send=Click(Box(Glyph("\uE724",Brushes.White,18),11,Hex("#5746D0"),11),Send,"Отправить  ·  Enter");
            var editor=Box(Split(Placeholder(draft,"Написать сообщение…"),send),6,Bg,12);
            attachment=Col();ShowAttachment();
            var paper=Click(Box(Row(Glyph("\uE723",Sub,15),Gap(Text("Файл до 10 МБ",12,Sub,true),6)),6,Paper,7),Pick,"Прикрепить файл или вставить снимок из буфера обмена");
            var diag=Click(Box(Row(Glyph("\uE9D9",Main,15),Gap(Text("Прикрепить диагностику",12,Main,true),6)),7,Soft,8),Diagnostic,
                "Сведения о компьютере помогут ИТ-специалисту найти причину неполадки.\nПеред отправкой вы сможете проверить данные.");
            var tools=Row(paper,Gap(diag,4));
            var area=Box(Col(attachment,editor,Gap(tools,0,8)),12,Paper,0);
            AllowDrop=true;
            PreviewDragOver-=DragFiles;PreviewDragOver+=DragFiles;
            PreviewDrop-=DropFiles;PreviewDrop+=DropFiles;
            return area;
        }
        void DragFiles(object sender,DragEventArgs e) {
            if(!listing&&e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=DragDropEffects.Copy;e.Handled=true;}
        }
        void DropFiles(object sender,DragEventArgs e){
            if(listing||e.Data.GetData(DataFormats.FileDrop) is not string[] paths)return;
            e.Handled=true;
            if(paths.Length!=1){Problem(new InvalidDataException("Прикрепляйте файлы по одному."));return;}
            Attach(()=>ChatAttachment.Load(paths[0]));
        }
        void Pick(){
            var open=new OpenFileDialog{Title="Прикрепить файл до 10 МБ",Filter="Все файлы|*.*"};
            if(open.ShowDialog(this)==true)Attach(()=>ChatAttachment.Load(open.FileName));
        }
        void Diagnostic(){
            var sample=shell.last;
            Attach(()=>{
                var report=shell.SupportReport(sample);
                return new("Spira-Report-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",Encoding.UTF8.GetBytes(report),Report:report);
            },true);
        }
        async void Attach(Func<ChatAttachment> prepare,bool confirm=false){
            if(loading||selected==null)return;
            var target=selected;
            loading=true;ShowAttachment();
            try{
                var prepared=await Task.Run(prepare);
                if(disposed||target!=selected||listing)return;
                if((confirm||prepared.Compressed)&&!Preview(prepared,true))return;
                file=prepared;
                draft.Focus();
            }catch(Exception e){if(!disposed)Problem(e);}
            finally{loading=false;if(!disposed&&!listing)ShowAttachment();}
        }
        void ShowAttachment(){
            attachment.Children.Clear();
            if(loading){attachment.Children.Add(Gap(Info("Готовим вложение…"),0,2,0,10));return;}
            if(file==null)return;
            var captured=file;
            var title=Text(file.Name,13,Main,true);
            var info=Col(title,Text((file.Compressed?"Сжато   ·   ":"")+SizeLabel(file.Bytes.Length),12,Sub));
            FrameworkElement view=info;
            if(file.Preview!=null){
                var g=new Grid();g.Children.Add(new Image{Source=file.Preview,Width=60,Height=46,HorizontalAlignment=A.Left});
                g.Children.Add(Gap(info,70));view=g;
            }
            if(file.Preview!=null||file.Report!=null)view=Click(view,()=>Preview(captured,false),"Предпросмотр");
            var bar=Split(view,Button("Убрать",()=>{file=null;ShowAttachment();},false,true));
            attachment.Children.Add(Gap(bar,3,2,0,9));
        }
        void Send(){
            if(selected==null||listing||loading||draft==null||(file==null&&string.IsNullOrWhiteSpace(draft.Text)))return;
            try{
                client.Queue(selected,draft.Text.Trim(),file?.Name??"",file?.Bytes);
                draft.Clear();file=null;drafts.Remove(selected);ShowAttachment();FillFeed(true);draft.Focus();
            }catch(Exception e){Problem(e);}
        }
    }
}
