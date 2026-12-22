using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace PeerDesk.Windows {
    internal sealed class BrandMark:Control {
        private readonly bool watermark;
        private static readonly Lazy<Bitmap> source=new Lazy<Bitmap>(()=>{
            using(var stream=typeof(BrandMark).Assembly.GetManifestResourceStream("PeerDesk.Windows.AADesk-Gold.png"))
            using(var image=Image.FromStream(stream))return new Bitmap(image);
        });
        internal BrandMark(bool small){
            watermark=small;AccessibleName="AADesk";TabStop=false;
            SetStyle(ControlStyles.Selectable,false);DoubleBuffered=true;
            Size=small?new Size(120,40):new Size(300,100);
        }
        protected override void OnPaint(PaintEventArgs e){
            var logo=source.Value;
            var g=e.Graphics;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            float scale=Math.Min((float)Width/logo.Width,(float)Height/logo.Height);
            int w=(int)(logo.Width*scale),h=(int)(logo.Height*scale);
            if(w<1||h<1)return;
            using(var attributes=new ImageAttributes()){
                var matrix=new ColorMatrix();
                if(watermark&&UiLocalization.Dark)matrix.Matrix33=.88f;
                if(!UiLocalization.Dark)matrix.Matrix00=matrix.Matrix11=matrix.Matrix22=.76f;
                attributes.SetColorMatrix(matrix);
                g.DrawImage(logo,new Rectangle((Width-w)/2,(Height-h)/2,w,h),0,0,logo.Width,logo.Height,GraphicsUnit.Pixel,attributes);
            }
        }
    }

    internal sealed class AboutDialog:Form {
        internal AboutDialog(){
            Name="AADeskAbout";Text=UiLocalization.Text("프로그램 정보");ShowIcon=false;
            StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;
            Font=new Font("Segoe UI",10);
            var layout=new TableLayoutPanel{Name="AboutContent",ColumnCount=2,RowCount=6,AutoSize=true,
                AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(24,10,24,18),Dock=DockStyle.Fill};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for(int i=0;i<6;i++)layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var logo=new BrandMark(false){Name="AboutLogo",Anchor=AnchorStyles.None,Margin=new Padding(12,4,12,14)};
            layout.Controls.Add(logo,0,0);layout.SetColumnSpan(logo,2);
            string[] names={"프로그램명","정식 명칭","버전","개발사"};
            string[] values={"AADesk","Anywhere Access Desktop",BuildVersion.Display,"AASystem"};
            for(int i=0;i<names.Length;i++){
                layout.Controls.Add(new Label{AutoSize=true,Text=UiLocalization.Text(names[i]),Margin=new Padding(4,7,28,7)},0,i+1);
                layout.Controls.Add(new Label{Name="AboutValue"+i,AutoSize=true,Text=values[i],Font=new Font(Font,FontStyle.Bold),Margin=new Padding(4,7,4,7)},1,i+1);
            }
            var close=new SoftButton{AutoSize=true,Text=UiLocalization.Text("닫기"),DialogResult=DialogResult.OK,
                Margin=new Padding(0,20,0,0),Anchor=AnchorStyles.Right};
            layout.Controls.Add(close,0,5);layout.SetColumnSpan(close,2);
            AcceptButton=CancelButton=close;Controls.Add(layout);UiLocalization.Apply(this);
        }
    }
}
