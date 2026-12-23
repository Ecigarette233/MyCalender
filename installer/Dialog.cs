using System;
using System.Drawing;
using System.Windows.Forms;

namespace MyCalenderSetup
{
    internal static class Dialog
    {
        public static readonly Color Ink=Color.FromArgb(27,43,55);
        public static readonly Color Muted=Color.FromArgb(90,107,119);
        public static readonly Color Teal=Color.FromArgb(0,116,110);
        public static readonly Color Red=Color.FromArgb(183,52,57);
        static readonly Color Line=Color.FromArgb(216,224,229);

        public static void Header(Form form,string title,string subtitle,int height)
        {
            form.SuspendLayout();
            form.AutoScaleDimensions=new SizeF(96,96);
            form.AutoScaleMode=AutoScaleMode.Dpi;
            form.ClientSize=new Size(548,height);
            form.StartPosition=FormStartPosition.CenterScreen;
            form.FormBorderStyle=FormBorderStyle.FixedDialog;
            form.MinimizeBox=form.MaximizeBox=false;
            form.Font=new Font("Microsoft YaHei UI",10);
            form.BackColor=Color.White;
            form.ForeColor=Ink;
            form.Text="MyCalender";
            var location=typeof(Dialog).Assembly.Location;
            if(location.Length>0) form.Icon=Icon.ExtractAssociatedIcon(location) ?? SystemIcons.Application;
            form.Controls.Add(new PictureBox { Location=new Point(28,25),Size=new Size(44,44),
                SizeMode=PictureBoxSizeMode.Zoom,Image=form.Icon.ToBitmap() });
            form.Controls.Add(new Label { Text=title,Font=new Font(form.Font.FontFamily,15,FontStyle.Bold),
                Location=new Point(84,18),AutoSize=true });
            Caption(form,subtitle,85,51,true);
            form.Controls.Add(new Panel { BackColor=Line,Location=new Point(28,height-82), Size=new Size(492,1) });
        }

        public static Label Caption(Form form,string text,int x,int y,bool muted)
        {
            var label=new Label { Text=text,Location=new Point(x,y),AutoSize=true,UseMnemonic=false,
                ForeColor=muted ? Muted : Ink, Font=muted ? new Font(form.Font.FontFamily,9) : form.Font };
            form.Controls.Add(label);
            return label;
        }

        public static Button Action(Form form,string text,int x,int y,int width,Color fill)
        {
            var button=new Button { Text=text,Location=new Point(x,y),Size=new Size(width,36),
                FlatStyle=FlatStyle.Flat,BackColor=fill,ForeColor=fill==Color.White ? Ink : Color.White,
                Cursor=Cursors.Hand };
            button.FlatAppearance.BorderSize=fill==Color.White ? 1 : 0;
            button.FlatAppearance.BorderColor=Line;
            form.Controls.Add(button);
            return button;
        }

        public static TextBox PathBox(Form form,string text,int y,int width)
        {
            var border=new Panel { Location=new Point(28,y),Size=new Size(width,36),BackColor=Line,Padding=new Padding(1) };
            var field=new Panel { Dock=DockStyle.Fill,BackColor=Color.White };
            var box=new TextBox { Name="path",Text=text,Location=new Point(9,7),Width=width-22,ForeColor=Ink,BorderStyle=BorderStyle.None };
            box.Enter+=delegate { border.BackColor=Teal; };
            box.Leave+=delegate { border.BackColor=Line; };
            field.Controls.Add(box);
            border.Controls.Add(field);
            form.Controls.Add(border);
            return box;
        }
    }
}
