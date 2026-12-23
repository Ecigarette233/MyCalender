using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private void PicturesClick(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu { PlacementTarget=(FrameworkElement)sender,
            Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem(menu,"添加图片",()=>ChoosePicture(this),!privateMode).Icon=Icon("\uEB9F");
        MenuItem(menu,"粘贴图片",()=>PastePicture(this,null,true),!privateMode,"Ctrl+V").Icon=Icon("\uE77F");
        menu.Items.Add(new Separator());
        MenuItem(menu,"管理图片",()=>ManageCards(true),!privateMode).Icon=Icon("\uE8A9");
        MenuItem(menu,"图片设置",()=>Preferences(SettingsPage.Pictures)).Icon=Icon("\uE713");
        menu.IsOpen=true;
    }

    private void ToggleNoteHeader(Guid id) => ChangeNote(id,n=>n with {
        HideTitle=!n.HideTitle,
        Height=n.Locked ? n.Height : Math.Max(StickyNote.MinHeight,n.Height+(n.HideTitle ? 32 : -32))
    });

    private static bool PictureError(Exception e) => e is IOException or InvalidDataException or
        UnauthorizedAccessException or COMException or NotSupportedException or ArgumentException or InvalidOperationException;

    private static byte[] PictureFile(string path)
    {
        using var stream=File.OpenRead(path);
        return NoteImages.Read(stream);
    }

    private static byte[]? PictureData(IDataObject data)
    {
        if(data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
        {
            if(files.Length!=1) throw new InvalidDataException("请一次选择一张图片。");
            return PictureFile(files[0]);
        }
        if(data.GetDataPresent("PNG",false) && data.GetData("PNG",false) is byte[] bytes) return bytes;
        if(data.GetDataPresent("PNG",false) && data.GetData("PNG",false) is Stream png)
        {
            if(png.CanSeek) png.Position=0;
            return NoteImages.Read(png);
        }
        if(data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
            return NoteImages.Encode(bitmap);
        return null;
    }

    private void ChoosePicture(Window owner,Guid? id=null)
    {
        var dialog=new OpenFileDialog { Title=id==null ? "添加桌面图片" : "插入图片",
            Filter="图片|*.png;*.jpg;*.jpeg;*.bmp" };
        if(dialog.ShowDialog(owner)!=true) return;
        try { AddPicture(PictureFile(dialog.FileName),id); }
        catch(Exception e) when(PictureError(e)) { MessageBox.Show(owner,e.Message,"无法添加图片"); }
    }

    private bool PastePicture(Window owner,Guid? id,bool explicitPaste=false)
    {
        try
        {
            var data=Clipboard.GetDataObject();
            // Spreadsheet selections can include both a bitmap and editable text.
            if(!explicitPaste && Keyboard.FocusedElement is TextBox && data?.GetDataPresent(DataFormats.UnicodeText)==true &&
                !data.GetDataPresent(DataFormats.FileDrop)) return false;
            if(data!=null && PictureData(data) is byte[] bytes)
            {
                AddPicture(bytes,id);
                return true;
            }
            if(explicitPaste) MessageBox.Show(owner,"剪贴板中没有图片。","粘贴图片");
        }
        catch(Exception e) when(PictureError(e)) { MessageBox.Show(owner,e.Message,"无法粘贴图片"); return true; }
        return false;
    }

    private void AddPicture(byte[] bytes,Guid? id=null,double? dropY=null)
    {
        if(privateMode || closing || !SaveNote()) return;
        // Pasting onto a blank note or another picture creates a separate desktop picture.
        if(id.HasValue && noteViews.TryGetValue(id.Value,out var target) &&
            (target.Body.Photo || (target.Body.Pictures.Length==0 && string.IsNullOrWhiteSpace(target.Body.Text)))) id=null;
        string key=NoteImages.Store(bytes);
        if(id.HasValue)
        {
            if(!noteViews.TryGetValue(id.Value,out var view)) return;
            view.Body.AddPicture(key,dropY);
            SaveNote();
            return;
        }
        var thumb=NoteImages.Load(key,480);
        double scale=Math.Min(356.0/thumb.PixelWidth,412.0/thumb.PixelHeight);
        AddNote(new StickyNote { Pictures=[new NotePicture(0,key)],HideTitle=!prefs.PictureTitle,Locked=prefs.PictureLocked,
            Width=Math.Max(StickyNote.MinWidth,Math.Round(thumb.PixelWidth*scale)),
            Height=Math.Max(StickyNote.MinHeight,Math.Round(thumb.PixelHeight*scale)+(prefs.PictureTitle ? 32 : 0)) });
    }

    private void PictureInput(Window window,Guid? id=null,NoteList? body=null)
    {
        window.AllowDrop=true;
        bool Enabled() => !privateMode && !closing && (id.HasValue || !originalBounds.HasValue);
        window.PreviewKeyDown+=(_,e)=>{
            if(Enabled() && e.Key==Key.V && Keyboard.Modifiers==ModifierKeys.Control && !e.IsRepeat)
                e.Handled=PastePicture(window,id);
        };
        static bool PictureDrag(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop) ||
            data.GetDataPresent("PNG",false) || data.GetDataPresent(DataFormats.Bitmap);
        void Over(object sender,DragEventArgs e)
        {
            if(!PictureDrag(e.Data)) return;
            e.Effects=Enabled() ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
            e.Handled=true;
        }
        window.PreviewDragEnter+=Over;
        window.PreviewDragOver+=Over;
        window.PreviewDrop+=(_,e)=>{
            Over(window,e);
            if(!e.Handled || e.Effects==DragDropEffects.None) return;
            try
            {
                if(PictureData(e.Data) is byte[] bytes)
                    AddPicture(bytes,id,body==null ? null : e.GetPosition(body).Y);
            }
            catch(Exception ex) when(PictureError(ex))
            {
                e.Effects=DragDropEffects.None;
                MessageBox.Show(window,ex.Message,"无法添加图片");
            }
        };
    }

    private static void PreviewPicture(Window owner,string id)
    {
        BitmapSource bitmap;
        try { bitmap=NoteImages.Load(id); }
        catch(Exception e) when(PictureError(e)) { MessageBox.Show(owner,e.Message,"无法查看原图"); return; }
        var area=SystemParameters.WorkArea;
        var window=Sheet(owner,"图片预览",Math.Min(area.Width*.86,Math.Max(360,bitmap.PixelWidth+30)),
            Math.Min(area.Height*.86,Math.Max(240,bitmap.PixelHeight+96)));
        window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var frame=Frame(window,window.Title);
        var image=new Image { Source=bitmap,Stretch=Stretch.Uniform,Cursor=Cursors.Hand };
        var scroll=new ScrollViewer { Content=image };
        bool full=false;
        var zoom=new Button { HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,8,0,0) };
        void Fit()
        {
            zoom.Content=full ? "适应窗口" : "查看原始大小";
            scroll.HorizontalScrollBarVisibility=scroll.VerticalScrollBarVisibility=
                full ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            image.Width=full ? bitmap.PixelWidth/VisualTreeHelper.GetDpi(window).DpiScaleX : double.NaN;
            image.Height=full ? bitmap.PixelHeight/VisualTreeHelper.GetDpi(window).DpiScaleY : double.NaN;
        }
        Fit();
        zoom.Click+=(_,_)=>{full=!full;Fit();};
        image.MouseLeftButtonDown+=(_,_)=>{full=!full;Fit();};
        DockPanel.SetDock(zoom,Dock.Bottom);
        frame.Children.Add(zoom);
        frame.Children.Add(scroll);
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)window.Close();};
        window.ShowDialog();
    }
}
