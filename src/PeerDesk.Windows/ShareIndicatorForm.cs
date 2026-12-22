using System;
using System.Drawing;
using System.Windows.Forms;
namespace PeerDesk.Windows {
    internal sealed class ShareIndicatorForm:Form {
        private bool finished,requested;
        private readonly Action stop;
        private NotifyIcon tray;
        private ContextMenuStrip actions;
        private readonly SoftButton stopButton;
        private void RequestStop(){
            if(finished||requested||IsDisposed)return;
            requested=true;stopButton.Enabled=false;stop();
        }
        internal void ShowActiveShare(){
            Show();
            if(IsDisposed||finished)return;
            // Keep an independent taskbar window and an explicit local Stop action.
            try{
                actions=new ContextMenuStrip();
                actions.Items.Add(UiLocalization.Text("공유 중지"),null,(s,e)=>RequestStop());
                tray=new NotifyIcon{Icon=SystemIcons.Warning,Text=UiLocalization.Text("AADesk — 공유 중"),ContextMenuStrip=actions};
                tray.DoubleClick+=(s,e)=>{if(!finished&&!IsDisposed){WindowState=FormWindowState.Normal;Activate();}};
                tray.Visible=true;
                tray.ShowBalloonTip(3000,UiLocalization.Text("AADesk — 공유 중"),Text,ToolTipIcon.Warning);
                WindowState=FormWindowState.Minimized;
            }catch(System.ComponentModel.Win32Exception){WindowState=FormWindowState.Normal;}
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                if(tray!=null){tray.Visible=false;tray.Dispose();tray=null;}
                if(actions!=null){actions.Dispose();actions=null;}
            }
            base.Dispose(disposing);
        }
        internal Func<System.Threading.Tasks.Task> SendText,SendFile;
        protected override bool ShowWithoutActivation {get{return true;}}
        internal ShareIndicatorForm(string peer,Action stopAction,bool inputAllowed=true){
            stop=stopAction;Name="ActiveShareIndicator";Text=UiLocalization.Text("AADesk — 공유 중");TopMost=true;ShowInTaskbar=true;
            FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;MinimizeBox=true;ClientSize=new Size(480,104);
            StartPosition=FormStartPosition.Manual;var area=Screen.PrimaryScreen.WorkingArea;Location=new Point(Math.Max(area.Left,area.Right-Width-12),area.Top+12);
            var message=new Label{Name="SharingPeer",AutoSize=false,Left=10,Top=10,Width=365,Height=42};UiLocalization.BindFormat(message,inputAllowed?"● {0} 님에게 화면·마우스·키보드 공유 중":"● {0} 님에게 화면만 공유 중",peer);
            UiLocalization.BindFormat(this,inputAllowed?"● {0} 님에게 화면·마우스·키보드 공유 중":"● {0} 님에게 화면만 공유 중",peer);
            var button=stopButton=new SoftButton{Name="StopActiveShare",Text=UiLocalization.Text("공유 중지"),ForeColor=Color.DarkRed,Left=380,Top=14,Width=85,Height=32,Padding=new Padding(3,2,3,2)};
            button.Click+=(s,e)=>RequestStop();
            FormClosing+=(s,e)=>{if(finished)return;e.Cancel=true;RequestStop();};
            Controls.Add(message);Controls.Add(button);
            var text=new SoftButton{Name="ShareSendText",Text=UiLocalization.Text("텍스트 보내기"),Left=10,Top=64,Width=125,Height=32};
            var file=new SoftButton{Name="ShareSendFile",Text=UiLocalization.Text("파일 보내기"),Left=145,Top=64,Width=125,Height=32};
            text.Click+=async(s,e)=>{text.Enabled=false;try{if(SendText!=null)await SendText();}finally{if(!text.IsDisposed)text.Enabled=true;}};
            file.Click+=async(s,e)=>{file.Enabled=false;try{if(SendFile!=null)await SendFile();}finally{if(!file.IsDisposed)file.Enabled=true;}};
            Controls.Add(text);Controls.Add(file);UiLocalization.Attach(this);
        }
        internal void Dismiss(){if(IsDisposed)return;finished=true;Close();Dispose();}
    }
}
