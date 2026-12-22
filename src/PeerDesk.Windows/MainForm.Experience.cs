using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
namespace PeerDesk.Windows {
    internal sealed partial class MainForm {
        private UserExperienceOptions experience;
        private TabControl mainUiTabs;
        private SettingsDialog settingsDialog;
        private ComboBox languageChoice,themeChoice;
        private bool appearanceLoading;
        private void InitializeUiExperience(Control root){
            mainUiTabs=new SoftTabs{Name="MainNavigation",Dock=DockStyle.Fill,Padding=new Point(14,6)};
            settingsTabs.TabPages.Remove(homePage);settingsTabs.TabPages.Remove(sessionPage);
            InitializeRoomPage();
            mainUiTabs.TabPages.Add(homePage);
            mainUiTabs.TabPages.Add(sessionPage);
            mainUiTabs.TabPages.Add(roomPage);
            var panel=root as TableLayoutPanel;if(panel==null)throw new InvalidOperationException("Main layout is missing.");
            panel.Controls.Add(mainUiTabs,0,1);
            var menu=new SoftButton{Name="OpenSettingsMenu",Text="☰",AutoSize=true,AccessibleName=UiLocalization.Text("설정"),Anchor=AnchorStyles.Right};
            var top=new TableLayoutPanel{ColumnCount=2,RowCount=1,AutoSize=true,Dock=DockStyle.Fill};
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,80));
            Control warning=panel.GetControlFromPosition(0,0);if(warning!=null){
                panel.Controls.Remove(warning);warning.Dock=DockStyle.Top;warning.MinimumSize=Size.Empty;
                Action constrain=()=>{int width=Math.Max(100,panel.ClientSize.Width-panel.Padding.Horizontal-92);var maximum=new Size(width,0);if(warning.MaximumSize!=maximum)warning.MaximumSize=maximum;};
                panel.SizeChanged+=(s,e)=>constrain();top.SizeChanged+=(s,e)=>constrain();constrain();top.Controls.Add(warning,0,0);
            }
            top.Controls.Add(menu,1,0);panel.Controls.Add(top,0,0);
            languageChoice=new ComboBox{Name="UiLanguage",DropDownStyle=ComboBoxStyle.DropDownList,Width=170};
            languageChoice.Items.AddRange(UiLocalization.Languages.Cast<object>().ToArray());
            themeChoice=new ComboBox{Name="UiTheme",DropDownStyle=ComboBoxStyle.DropDownList,Width=180};
            themeChoice.Items.AddRange(new object[]{UiLocalization.Text("기본 (밝게)"),UiLocalization.Text("다크 모드")});
            appearanceLoading=true;
            languageChoice.SelectedIndex=Array.FindIndex(UiLocalization.Languages,x=>x.Code==experience.Language);themeChoice.SelectedIndex=experience.Dark?1:0;
            appearanceLoading=false;
            settingsDialog=new SettingsDialog(settingsTabs,languageChoice,themeChoice);
            roomSettingsMenu=menu;
            var popup=new ContextMenuStrip{Name="AADeskMenu",ShowImageMargin=false};
            var settingsItem=new ToolStripMenuItem("설정"){Name="SettingsItem"};
            var aboutItem=new ToolStripMenuItem("프로그램 정보"){Name="AboutItem"};
            popup.Items.Add(settingsItem);popup.Items.Add(new ToolStripSeparator());popup.Items.Add(aboutItem);
            menu.ContextMenuStrip=popup;
            popup.Opening+=(s,e)=>{
                settingsItem.Enabled=!IsRoomGuest&&!roomBusy&&!shutdownBusy;
                aboutItem.Enabled=!shutdownBusy;
                popup.BackColor=UiTheme.Surface(UiLocalization.Dark);
                popup.ForeColor=UiTheme.Foreground(UiLocalization.Dark);
            };
            settingsItem.Click+=(s,e)=>OpenSettingsDialog(null);
            aboutItem.Click+=(s,e)=>{using(var about=new AboutDialog())about.ShowDialog(this);};
            menu.Click+=(s,e)=>popup.Show(menu,new Point(menu.Width,menu.Height),ToolStripDropDownDirection.BelowLeft);
            menu.Disposed+=(s,e)=>popup.Dispose();
            languageChoice.SelectedIndexChanged+=(s,e)=>ChangeUiAppearance();themeChoice.SelectedIndexChanged+=(s,e)=>ChangeUiAppearance();
            UiLocalization.Select(experience.Language,experience.Dark);
            FormClosed+=(s,e)=>{if(settingsDialog!=null){settingsDialog.Dispose();settingsDialog=null;}};
            RefreshUiAppearance();
        }
        private void ChangeUiAppearance(){
            if(appearanceLoading||experience==null||languageChoice.SelectedIndex<0||themeChoice.SelectedIndex<0)return;
            try{
                var choice=(UiLanguage)languageChoice.SelectedItem;experience.SetAppearance(choice.Code,themeChoice.SelectedIndex==1);
                UiLocalization.Select(experience.Language,experience.Dark);experienceWarning.Text="";
            }catch(Exception){
                appearanceLoading=true;languageChoice.SelectedIndex=Array.FindIndex(UiLocalization.Languages,x=>x.Code==experience.Language);themeChoice.SelectedIndex=experience.Dark?1:0;appearanceLoading=false;
                experienceWarning.Text=UiLocalization.Text("화면 설정을 저장하지 못했습니다. 기존 설정과 원본 파일을 유지합니다.");
            }
        }
        private void OnUiAppearanceChanged(){if(IsDisposed)return;if(InvokeRequired){try{BeginInvoke(new Action(RefreshUiAppearance));}catch(InvalidOperationException){}}else RefreshUiAppearance();}
        private void RefreshUiAppearance(){
            UiLocalization.BindFormat(this,"AADesk — 에이에이데스크  v{0}",BuildVersion.Display);
            UiLocalization.Apply(this);if(settingsDialog!=null)UiLocalization.Apply(settingsDialog);
            if(themeChoice!=null){int selected=themeChoice.SelectedIndex;appearanceLoading=true;themeChoice.Items[0]=UiLocalization.Text("기본 (밝게)");themeChoice.Items[1]=UiLocalization.Text("다크 모드");themeChoice.SelectedIndex=selected;appearanceLoading=false;}
        }
        private void OpenSettingsDialog(TabPage page){if(!IsRoomGuest&&!roomBusy&&settingsDialog!=null&&!shutdownBusy)settingsDialog.ShowPage(this,settingsTabs,page);}
        private void ShowHomePage(){if(mainUiTabs!=null)mainUiTabs.SelectedTab=homePage;}
        private PeerTrustStore peerTrust;
        private readonly ListBox trustedPeersList=new ListBox{Name="TrustedPeerList",Width=610,Height=100};
        private bool pairingBusy;

        private void RefreshTrustedPeers(){trustedPeersList.Items.Clear();if(peerTrust.Warning!=null){experienceWarning.Text=peerTrust.Warning;return;}foreach(var peer in peerTrust.List())trustedPeersList.Items.Add(peer);}
        internal string ConfirmPeerForSession(string sid,byte[] localHello,byte[] remoteHello,System.Threading.CancellationToken ct){
            if(InvokeRequired)throw new InvalidOperationException("Peer trust must be confirmed on the UI thread.");
            if(pairingBusy||shutdownBusy||ct.IsCancellationRequested||client==null||!registrationVerified)return null;
            var c=client;long epoch=autoEpoch,credentialRevision=c.CredentialRevision;var session=known.FirstOrDefault(x=>x.SessionId==sid&&x.Status=="Connected");if(session==null)return null;
            string peer=session.TargetDeviceId==c.DeviceId?session.InitiatorDeviceId:session.TargetDeviceId;
            string fingerprint=SecurePeerChannel.CandidateFingerprint(remoteHello),existing=peerTrust.Find(c.ServerUrl,c.CertificateSha256,peer);
            if(automaticRoomSessions.Contains(sid)&&(!RoomLive||!CanAutoApproveRoom(session)))return null;
            if(existing!=null){if(!String.Equals(existing,fingerprint,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(UiLocalization.Text("상대 PC의 보안 키가 변경되었습니다. 연결을 중지합니다. 상대방에게 확인한 뒤 신뢰 설정을 직접 삭제해야 합니다."));return existing;}
            pairingBusy=true;
            try {using(var dialog=new PeerTrustDialog(peer,fingerprint,PeerTrustDialog.ComparisonCode(localHello,remoteHello))){
                using(ct.Register(()=>{try{if(dialog.IsHandleCreated&&!dialog.IsDisposed)dialog.BeginInvoke(new Action(()=>{if(!dialog.IsDisposed){dialog.DialogResult=DialogResult.Cancel;dialog.Close();}}));}catch(InvalidOperationException){}})){
                    if(ct.IsCancellationRequested||dialog.ShowDialog(this)!=DialogResult.OK)return null;
                }
            }
                if(ct.IsCancellationRequested||shutdownBusy||epoch!=autoEpoch||c.CredentialRevision!=credentialRevision||!ReferenceEquals(c,client)||!known.Any(x=>x.SessionId==sid&&x.Status=="Connected"))return null;
                peerTrust.Trust(c.ServerUrl,c.CertificateSha256,peer,fingerprint);RefreshTrustedPeers();return fingerprint;
            }finally{pairingBusy=false;}
        }
        private readonly ComboBox sizeChoice=new ComboBox{Name="ScreenResolution",DropDownStyle=ComboBoxStyle.DropDownList,Width=140};
        private readonly ComboBox roomSize=new ComboBox{Name="RoomResolution",DropDownStyle=ComboBoxStyle.DropDownList,Width=140};
        private int RequestedHeight {get{return new[]{0,720,1080}[Math.Max(0,sizeChoice.SelectedIndex)];}}
        private readonly ComboBox fpsChoice=new ComboBox{Name="FrameLimit",DropDownStyle=ComboBoxStyle.DropDownList,Width=140};
        private readonly ComboBox roomFps=new ComboBox{Name="RoomFrameLimit",DropDownStyle=ComboBoxStyle.DropDownList,Width=140};
        private int RequestedFps {get{return new[]{0,10,15,30}[Math.Max(0,fpsChoice.SelectedIndex)];}}
        private readonly ComboBox qualityChoice=new ComboBox{Name="QualityChoice",DropDownStyle=ComboBoxStyle.DropDownList,Width=220};
        private readonly Label experienceWarning=new Label{Name="ExperienceWarning",AutoSize=true,ForeColor=Color.DarkRed,MaximumSize=new Size(640,0)};
        private bool qualityUiLoading;private bool monitorUiLoading;private int selectedMonitor;
        private readonly ComboBox monitorChoice=new ComboBox{Name="SharedMonitorChoice",DropDownStyle=ComboBoxStyle.DropDownList,Width=360};
        private string[] monitorNames;
        private ShareIndicatorForm activeShareIndicator;
        private string indicatorSession;
        private FormWindowState? beforeConnection;
        private void MinimizeForConnection(){
            if(shutdownBusy||IsDisposed||!Visible||!Enabled||WindowState==FormWindowState.Minimized)return;
            beforeConnection=WindowState;
            WindowState=FormWindowState.Minimized;
        }
        private void RestoreAfterConnection(){
            if(activeShareIndicator!=null||viewer!=null&&!viewer.IsDisposed)return;
            var restore=beforeConnection;beforeConnection=null;
            if(!shutdownBusy&&!IsDisposed&&restore.HasValue&&WindowState==FormWindowState.Minimized)
                WindowState=restore.Value;
        }
        private void ShowRemoteViewer(ViewerForm opened){
            opened.FirstDisplay+=()=>{
                if(ReferenceEquals(viewer,opened)&&!opened.IsDisposed&&!opened.Disposing)MinimizeForConnection();
            };
            opened.FormClosed+=(s,e)=>{
                if(ReferenceEquals(viewer,opened))viewer=null;
                RestoreAfterConnection();
            };
            // An owned viewer would minimize alongside its owner. Shutdown closes it explicitly.
            opened.Show();
        }
        private void SyncShareIndicator(){
            if(roomStop!=null&&!shutdownBusy)roomStop.Visible=roomId!=null&&sharing!=null&&sharing.IsRunning;
            if(shutdownBusy||sharing==null||!sharing.IsRunning||!ReferenceEquals(monitoredSharing,sharing)){if(activeShareIndicator!=null){activeShareIndicator.Dismiss();activeShareIndicator=null;indicatorSession=null;RestoreAfterConnection();}return;}
            if(activeShareIndicator!=null&&!activeShareIndicator.IsDisposed&&indicatorSession==sharing.SessionId)return;
            if(activeShareIndicator!=null)activeShareIndicator.Dismiss();
            var item=known.FirstOrDefault(x=>x.SessionId==sharing.SessionId);string peer=item==null?UiLocalization.Text("상대 PC"):item.InitiatorDeviceId;
            indicatorSession=sharing.SessionId;
            activeShareIndicator=new ShareIndicatorForm(peer,StopShare,sharing.InputSharingActive){
                SendText=()=>ShareFeatureAction(false),SendFile=()=>ShareFeatureAction(true)};
            activeShareIndicator.ShowActiveShare();
            MinimizeForConnection();
        }
        private Label ExperienceHeading(string caption){
            return new Label{Name="SectionTitle",Text=UiLocalization.Text(caption),AutoSize=true,
                Font=new Font(Font.FontFamily,12f,FontStyle.Bold),Padding=new Padding(10,7,10,7),Margin=new Padding(4,10,4,8)};
        }
        private FlowLayoutPanel ExperienceSection(TabControl tabs,string name,string title){
            var page=new TabPage(UiLocalization.Text(title)){Name=name};
            var flow=new FlowLayoutPanel{Name=name+"Content",Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,
                WrapContents=false,AutoScroll=true,Padding=new Padding(14,4,14,18)};
            page.Controls.Add(flow);tabs.TabPages.Add(page);
            bool busy=false;
            Action fit=()=>{
                if(busy||flow.IsDisposed||flow.ClientSize.Width<100)return;
                busy=true;
                try{
                    int available=Math.Max(80,flow.ClientSize.Width-flow.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth);
                    foreach(Control child in flow.Controls){
                        int width=Math.Max(60,available-child.Margin.Horizontal);
                        if(child is Label||child is CheckBox){
                            // Reserve the checkbox glyph before measuring wrapped captions.
                            int textWidth=Math.Max(40,width-child.Padding.Horizontal-(child is CheckBox?child.Font.Height+12:0));
                            var size=TextRenderer.MeasureText(child.Text,child.Font,new Size(textWidth,0),
                                TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl);
                            child.AutoSize=false;if(!child.MaximumSize.IsEmpty)child.MaximumSize=Size.Empty;
                            var target=new Size(width,Math.Max(size.Height,child.Font.Height)+child.Padding.Vertical+6);
                            if(child.Size!=target)child.Size=target;
                        }else if(child is Button){
                            var max=new Size(width,0);if(child.MaximumSize!=max)child.MaximumSize=max;
                        }else if(child.Width!=width)child.Width=width;
                    }
                }finally{busy=false;}
            };
            flow.Layout+=(s,e)=>fit();flow.VisibleChanged+=(s,e)=>fit();flow.FontChanged+=(s,e)=>fit();
            flow.ControlAdded+=(s,e)=>{
                var child=e.Control;
                if(child.Name!="SectionTitle")child.Margin=new Padding(6,3,6,child is ComboBox||child is Panel&&child.Controls.Count==1&&child.Controls[0] is ComboBox?12:5);
                child.TextChanged+=(sender,args)=>fit();
            };
            return flow;
        }
        private void InitializeExperience(string settingsPath) {
            experience=new UserExperienceOptions(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath)),"experience.json"));
            var page=new TabPage(UiLocalization.Text("화면·편의")){Name="ExperiencePage",Padding=new Padding(6)};
            var sections=new SoftTabs{Name="ExperienceSections",Dock=DockStyle.Fill,Multiline=true,Padding=new Point(12,6)};
            var flow=ExperienceSection(sections,"DisplayOptions","화질·화면");
            var connection=ExperienceSection(sections,"ConnectionOptions","연결·권한");
            var peers=ExperienceSection(sections,"PeerOptions","확인한 상대 PC");
            var support=ExperienceSection(sections,"SupportOptions","진단·업데이트");
            AddSecureOptions(connection,settingsPath);
            flow.Controls.Add(ExperienceHeading("화면 공유 설정"));
            flow.Controls.Add(new Label{Text=UiLocalization.Text("내 화면 공유 화질"),AutoSize=true,Font=new Font(Font,FontStyle.Bold)});
            qualityChoice.Items.AddRange(new object[]{UiLocalization.Text("자동 (권장)"),UiLocalization.Text("화질 우선"),UiLocalization.Text("속도 우선")});
            qualityUiLoading=true;qualityChoice.SelectedIndex=(int)experience.Quality;qualityUiLoading=false;
            flow.Controls.Add(SettingsDialog.ChoiceSlot(qualityChoice,true));
            flow.Controls.Add(new Label{Text=UiLocalization.Text("프레임 상한"),AutoSize=true});
            foreach(var choice in new[]{fpsChoice,roomFps}){
                choice.Items.AddRange(new object[]{UiLocalization.Text("자동 (권장)"),"≤ 10 FPS","≤ 15 FPS","≤ 30 FPS"});
                choice.SelectedIndex=0;
            }
            flow.Controls.Add(SettingsDialog.ChoiceSlot(fpsChoice,true));
            flow.Controls.Add(new Label{Text=UiLocalization.Text("해상도"),AutoSize=true});
            foreach(var choice in new[]{sizeChoice,roomSize}){
                choice.Items.AddRange(new object[]{UiLocalization.Text("자동 (권장)"),"720p","1080p"});
                choice.SelectedIndex=0;
            }
            flow.Controls.Add(SettingsDialog.ChoiceSlot(sizeChoice,true));
            sizeChoice.SelectedIndexChanged+=(s,e)=>{
                roomSize.SelectedIndex=sizeChoice.SelectedIndex;
                if(sharing!=null)sharing.RequestedHeight=RequestedHeight;
            };
            roomSize.SelectedIndexChanged+=(s,e)=>sizeChoice.SelectedIndex=roomSize.SelectedIndex;
            fpsChoice.SelectedIndexChanged+=(s,e)=>{
                roomFps.SelectedIndex=fpsChoice.SelectedIndex;
                if(sharing!=null)sharing.FrameLimit=RequestedFps;
            };
            roomFps.SelectedIndexChanged+=(s,e)=>fpsChoice.SelectedIndex=roomFps.SelectedIndex;
            flow.Controls.Add(new Label{Text=UiLocalization.Text("상대에게 보여줄 화면 (연결 전에 선택)"),AutoSize=true});
            var screens=Screen.AllScreens;monitorNames=screens.Select(x=>x.DeviceName).ToArray();monitorChoice.Items.Add(UiLocalization.Text("모든 모니터"));
            foreach(var screen in screens)monitorChoice.Items.Add(screen.DeviceName+" — "+screen.Bounds.Width+"×"+screen.Bounds.Height);
            monitorChoice.SelectedIndex=0;monitorChoice.Enabled=autoCaptureScope.IsDesktop;flow.Controls.Add(SettingsDialog.ChoiceSlot(monitorChoice,true));
            monitorChoice.SelectedIndexChanged+=(s,e)=>{
                if(monitorUiLoading||!monitorChoice.Enabled)return;
                if(lifecycleBusy||shutdownBusy||sharing!=null||known.Any(x=>IsLive(x.Status))){monitorUiLoading=true;monitorChoice.SelectedIndex=selectedMonitor;monitorUiLoading=false;experienceWarning.Text=UiLocalization.Text("모니터를 바꾸려면 연결과 요청을 먼저 종료하세요.");return;}
                try{var next=monitorChoice.SelectedIndex==0?CaptureScope.ForDesktopShare():CaptureScope.ForMonitorShare(monitorNames[monitorChoice.SelectedIndex-1]);InvalidateAutomation();autoCaptureScope=next;selectedMonitor=monitorChoice.SelectedIndex;experienceWarning.Text="";}
                catch(Exception ex){monitorUiLoading=true;monitorChoice.SelectedIndex=selectedMonitor;monitorUiLoading=false;experienceWarning.Text=ex.Message;}
            };
            flow.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(620,0),Text=UiLocalization.Text("자동은 네트워크 상태에 맞춰 조절합니다. 글자가 흐리면 화질 우선과 1080p를 선택하세요.")});
            peers.Controls.Add(ExperienceHeading("확인한 상대 PC"));
            peers.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(620,0),Text=UiLocalization.Text("최근 연결 목록에서 오른쪽 클릭 → 별명·즐겨찾기 편집. 별명은 내 PC에서만 보이며 상대 ID·접속 권한은 바꾸지 않습니다.")});
            experienceWarning.Text=experience.Warning??"";
            experienceWarning.Dock=DockStyle.Bottom;experienceWarning.Padding=new Padding(6);
            Action warningLayout=()=>{
                experienceWarning.MaximumSize=new Size(Math.Max(100,page.ClientSize.Width-16),0);
                experienceWarning.Visible=!String.IsNullOrEmpty(experienceWarning.Text);
            };
            experienceWarning.TextChanged+=(s,e)=>warningLayout();page.SizeChanged+=(s,e)=>warningLayout();warningLayout();
            peerTrust=new PeerTrustStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath)),"trusted-peers.bin"));
            peers.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(620,0),Text=UiLocalization.Text("이 목록은 이 PC에 저장된 확인 기록입니다. 서버의 PC 등록이나 접속 권한은 바꾸지 않습니다. 기록을 지우면 다음 연결에서 확인 코드를 다시 비교합니다.")});peers.Controls.Add(trustedPeersList);
            var forget=new SoftButton{Name="ForgetTrustedPeer",Text=UiLocalization.Text("선택한 PC의 확인 기록 지우기"),AutoSize=true};peers.Controls.Add(forget);
            forget.Click+=(s,e)=>{if(shutdownBusy||known.Any(x=>IsLive(x.Status))){experienceWarning.Text=UiLocalization.Text("진행 중인 연결·승인 요청을 먼저 종료해 주세요.");return;}var selected=trustedPeersList.SelectedItem as TrustedPeer;if(selected==null)return;
                if(MessageBox.Show(this,UiLocalization.Text("이 PC에 저장된 확인 기록을 지울까요? 서버의 PC 등록이나 접속 권한은 바뀌지 않습니다. 다음 연결에서는 양쪽 확인 코드를 다시 비교해야 합니다."),UiLocalization.Text("확인 기록 지우기"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                try{peerTrust.Forget(selected.ServerUrl,selected.ServerPin,selected.PeerId);RefreshTrustedPeers();}catch(Exception ex){experienceWarning.Text=ex.Message;}};
            RefreshTrustedPeers();
            support.Controls.Add(ExperienceHeading("문제 진단"));
            AddDiagnosticLogOptions(support);AddUpdateOptions(support);
            page.Controls.Add(sections);page.Controls.Add(experienceWarning);settingsTabs.TabPages.Add(page);
            qualityChoice.SelectedIndexChanged+=(s,e)=>{
                if(qualityUiLoading||qualityChoice.SelectedIndex<0)return;
                try {var selected=(QualityMode)qualityChoice.SelectedIndex;experience.SetQuality(selected);if(sharing!=null)sharing.QualityMode=selected;experienceWarning.Text="";}
                catch(Exception ex){experienceWarning.Text=ex.Message;qualityUiLoading=true;qualityChoice.SelectedIndex=(int)experience.Quality;qualityUiLoading=false;}
            };
            var menu=new ContextMenuStrip();var edit=menu.Items.Add(UiLocalization.Text("별명·즐겨찾기 편집"));
            edit.Click+=(s,e)=>EditPeerBookmark();
            menu.Opening+=(s,e)=>edit.Enabled=historyList.SelectedItem is ConnectionHistoryRecord&&client!=null&&!lifecycleBusy&&!shutdownBusy;
            historyList.ContextMenuStrip=menu;
            FormClosed+=(s,e)=>{if(activeShareIndicator!=null){activeShareIndicator.Dismiss();activeShareIndicator=null;}};
        }
        // Local diagnostic log folder: opens only the exact fixed folder in Explorer; nothing is uploaded.
        private void AddDiagnosticLogOptions(FlowLayoutPanel flow){
            var open=new SoftButton{Name="OpenDiagnosticLogs",Text=UiLocalization.Text("\uC9C4\uB2E8 \uB85C\uADF8 \uD3F4\uB354 \uC5F4\uAE30"),AutoSize=true};
            flow.Controls.Add(open);
            flow.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(620,0),Text=UiLocalization.Text("\uC9C4\uB2E8 \uAE30\uB85D\uC740 \uC774 PC\uC5D0\uB9CC \uC800\uC7A5\uB418\uACE0 \uC790\uB3D9\uC73C\uB85C \uBCF4\uB0B4\uC9C0 \uC54A\uC2B5\uB2C8\uB2E4. \uD654\uBA74\u00B7\uC785\uB825 \uB0B4\uC6A9, \uC8FC\uC18C, \uBE44\uBC00\uBC88\uD638, \uC5F0\uACB0 ID\uB294 \uB0A8\uAE30\uC9C0 \uC54A\uC73C\uBA70 \uCD5C\uB300 3MiB(1MiB \uD30C\uC77C 3\uAC1C)\uAE4C\uC9C0\uB9CC \uBCF4\uAD00\uD569\uB2C8\uB2E4.")});
            open.Click+=(s,e)=>{
                try{
                    string folder=DiagnosticLog.Directory;if(String.IsNullOrEmpty(folder))throw new InvalidOperationException();
                    Directory.CreateDirectory(folder);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName="explorer.exe",Arguments="\""+folder+"\"",UseShellExecute=true});
                }catch{experienceWarning.Text=UiLocalization.Text("\uC9C4\uB2E8 \uB85C\uADF8 \uD3F4\uB354\uB97C \uC5F4 \uC218 \uC5C6\uC2B5\uB2C8\uB2E4.");}
            };
        }
        private void ApplyExperience(MediaSharingSession candidate){if(experience!=null)candidate.QualityMode=experience.Quality;candidate.FrameLimit=RequestedFps;candidate.RequestedHeight=RequestedHeight;candidate.AllowRemoteInput=inputPermissionChoice.Checked;}
        private void EditPeerBookmark(){
            var row=historyList.SelectedItem as ConnectionHistoryRecord;if(row==null||client==null||lifecycleBusy||shutdownBusy)return;
            string url=client.ServerUrl,pin=client.CertificateSha256,id=row.TargetDeviceId;
            var old=experience.Find(url,pin,id);
            using(var dialog=new Form{Text=UiLocalization.Text("PC 별명·즐겨찾기"),ClientSize=new Size(390,165),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
                var title=new Label{Text=UiLocalization.Text("상대 ID: ")+id,Left=16,Top=15,AutoSize=true};
                var alias=new TextBox{Name="PeerAlias",Left=16,Top=45,Width=350,MaxLength=40,Text=old==null?"":old.Alias};
                var favorite=new CheckBox{Name="PeerFavorite",Text=UiLocalization.Text("★ 즐겨찾기로 목록 위에 표시"),Left=16,Top=78,Width=350,Checked=old!=null&&old.Favorite};
                var ok=new System.Windows.Forms.Button{Text=UiLocalization.Text("저장"),Left=210,Top=118,DialogResult=DialogResult.OK};
                var cancel=new System.Windows.Forms.Button{Text=UiLocalization.Text("취소"),Left=290,Top=118,DialogResult=DialogResult.Cancel};
                dialog.Controls.AddRange(new Control[]{title,alias,favorite,ok,cancel});dialog.AcceptButton=ok;dialog.CancelButton=cancel;
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try {experience.Set(url,pin,id,alias.Text,favorite.Checked);UpdateHistoryList();}
                catch(Exception ex){ShowError(ex);}
            }
        }
    }
}
