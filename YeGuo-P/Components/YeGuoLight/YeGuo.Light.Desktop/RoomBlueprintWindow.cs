using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YeGuo.Light.Protocol.Abstractions;

namespace YeGuo.Light.Desktop
{
    internal sealed class RoomBlueprintWindow : Window
    {
        public RoomBlueprintWindow(IRoomBlueprintSource source)
        {
            Title="房间蓝图";Width=420;SizeToContent=SizeToContent.Height;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;
            ConsoleStyle.Dialog(this);
            var body=new StackPanel{Margin=new Thickness(18)};
            Content=body;
            int type,count;string status;
            var code=source.GetRoomBlueprint(out type,out count,out status);
            var header=new TextBlock{FontSize=16,FontWeight=FontWeights.SemiBold,Text=code==null?"房间蓝图":"房型 "+type+" · "+count+" 件家具",Margin=new Thickness(0,0,0,12)};
            body.Children.Add(header);
            if(code==null){body.Children.Add(new TextBlock{Text=status,TextWrapping=TextWrapping.Wrap});return;}
            var name=new TextBox{Text="房间 "+type+" "+DateTime.Now.ToString("MMdd HHmmss"),MaxLength=52,Padding=new Thickness(8)};
            ConsoleStyle.Field(name);body.Children.Add(name);
            var share=new TextBox{Text=code,IsReadOnly=true,TextWrapping=TextWrapping.NoWrap,Height=36,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,8,0,8),Padding=new Thickness(8)};
            ConsoleStyle.Field(share);body.Children.Add(share);
            var row=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            body.Children.Add(row);
            var message=new TextBlock{Margin=new Thickness(0,8,0,0),TextWrapping=TextWrapping.Wrap,FontSize=12,Foreground=new SolidColorBrush(Color.FromRgb(83,95,108))};
            body.Children.Add(message);
            var copy=ConsoleStyle.Action("复制",null);copy.Margin=new Thickness(0,0,5,0);
            var save=ConsoleStyle.Action("保存",null,true);save.Margin=new Thickness(5,0,0,0);
            row.Children.Add(copy);row.Children.Add(save);
            copy.Click+=(o,e)=>{
                try{Clipboard.SetText(code);message.Text="已复制";}
                catch(Exception){share.Focus();share.SelectAll();message.Text="剪贴板正忙，按 Ctrl+C 复制已选中的口令。";}
            };
            save.Click+=(o,e)=>{
                try
                {
                    var label=name.Text.Trim().TrimEnd('.');
                    if(label.Length==0||label.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                        throw new IOException("请输入有效的蓝图名称。");
                    var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YeGuo","RoomBlueprints");
                    Directory.CreateDirectory(dir);
                    var path=Path.Combine(dir,label+".ygr");
                    if(File.Exists(path))throw new IOException("蓝图名称已存在，请更换名称。");
                    using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var text=new StreamWriter(file))text.Write(code);
                    message.Text="已保存";
                }
                catch(Exception ex){message.Text=ex.Message;}
            };
        }
    }
}