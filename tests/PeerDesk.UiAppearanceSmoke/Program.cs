using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using PeerDesk.Windows;

static class Program {
    static int count;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    static T Field<T>(object o,string name){return (T)o.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(o);}
    static IEnumerable<Control> Children(Control c){yield return c;foreach(Control child in c.Controls)foreach(var next in Children(child))yield return next;}
    static bool WithinAncestors(Control control){var rect=control.RectangleToScreen(control.ClientRectangle);for(var p=control.Parent;p!=null;p=p.Parent)if(!p.RectangleToScreen(p.ClientRectangle).Contains(rect))return false;return true;}
    static void Paint(Form form,string path){using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}}
    [STAThread] static int Main(string[] args){
        var watch=Stopwatch.StartNew();
        string dir=Path.Combine(Path.GetTempPath(),"remote-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        var deadline=new System.Threading.Timer(_=>{Console.Error.WriteLine("OWN_UI_FIXTURE_DEADLINE_25S");Environment.Exit(124);},null,25000,System.Threading.Timeout.Infinite);
        bool quick=Environment.GetEnvironmentVariable("PEERDESK_UI_QUICK")=="1";
        try{
            Check(UiLocalization.Languages.Select(x=>x.Code).SequenceEqual(new[]{"ko","en","ja","zh-CN","ru","fr","hi"}),"seven supported languages, simplified Chinese only");
            var catalogs=(Dictionary<string,Dictionary<string,string>>)typeof(UiLocalization).GetField("catalogs",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
            var ko=catalogs["ko"];
            Check(ko.Count>=100,"embedded source catalog loaded");
            foreach(var language in UiLocalization.Languages){
                var catalog=catalogs[language.Code];
                Check(catalog.Count==ko.Count&&catalog.Keys.OrderBy(x=>x).SequenceEqual(ko.Keys.OrderBy(x=>x)),"complete matching keys "+language.Code);
                Check(catalog.Values.All(x=>!String.IsNullOrWhiteSpace(x)),"nonempty translations "+language.Code);
                bool placeholders=true;foreach(var pair in catalog){var original=ko[pair.Key];var a=System.Text.RegularExpressions.Regex.Matches(original,@"\{\d+(?:[^}]*)\}").Cast<System.Text.RegularExpressions.Match>().Select(x=>x.Value).OrderBy(x=>x).ToArray();var b=System.Text.RegularExpressions.Regex.Matches(pair.Value,@"\{\d+(?:[^}]*)\}").Cast<System.Text.RegularExpressions.Match>().Select(x=>x.Value).OrderBy(x=>x).ToArray();placeholders&=a.SequenceEqual(b);}Check(placeholders,"format placeholders preserved "+language.Code);
            }
            UiLocalization.Select("ko",false);
            if(args.Contains("--tab-strip")){
                using(var host=new Panel{Size=new Size(492,110)})
                using(var strip=new SoftTabs{Dock=DockStyle.Fill,Font=new Font("Segoe UI",10)}){
                    host.Controls.Add(strip);
                    foreach(string name in new[]{"ID로 연결","연결 관리","공유방"})strip.TabPages.Add(name);
                    host.CreateControl();strip.CreateControl();
                    foreach(bool dark in new[]{false,true}){
                        UiTheme.Apply(strip,dark);
                        for(int index=0;index<strip.TabCount;index++){
                            strip.SelectedIndex=index;
                            using(var image=new Bitmap(strip.Width,strip.Height)){
                                strip.DrawToBitmap(image,strip.ClientRectangle);
                                int end=strip.DisplayRectangle.Top;
                                var bg=UiTheme.Background(dark);
                                Check(end>0&&image.GetPixel(image.Width-10,end/2).ToArgb()==bg.ToArgb(),"no native strip "+dark+" "+index);
                                if(dark){
                                    int bright=0;
                                    for(int y=0;y<end;y++)for(int x=0;x<image.Width;x++){
                                        var pixel=image.GetPixel(x,y);
                                        if(pixel.R>220&&pixel.G>220&&pixel.B>220)bright++;
                                    }
                                    Check(bright==0,"no light seams "+index+" count="+bright);
                                }
                                if(args.Length>1&&index==0)image.Save(Path.Combine(args[1],dark?"dark.png":"light.png"));
                            }
                        }
                    }
                }
                return 0;
            }
            string settings=Path.Combine(dir,"settings.json");
            using(var form=new MainForm(Path.Combine(dir,"history.json"),settings,null)){
                if(args.Contains("--settings-layout")){
                    using(var host=new Panel{Size=new Size(1600,1200)})
                    using(var window=Field<SettingsDialog>(form,"settingsDialog")){
                        window.TopLevel=false;host.Controls.Add(window);host.CreateControl();window.Visible=true;

                        int failures=0,checks=0;
                        var language=UiLocalization.Languages.Single(l=>l.Code==(args.Length>1?args[1]:"ko"));
                        foreach(float points in new[]{10f,15f}){
                            Console.WriteLine("LAYOUT "+language.Code+" "+points+" elapsed="+watch.ElapsedMilliseconds);
                            window.Font=new Font("Segoe UI",points);
                            UiLocalization.Select(language.Code,points>10);UiLocalization.Apply(window);
                            foreach(int width in new[]{820,640}){
                                window.ClientSize=new Size(width,width==820?680:480);
                                foreach(var combo in Children(window).OfType<ComboBox>().ToArray()){
                                    var ancestors=new List<Control>();
                                    for(Control p=combo.Parent;p!=null&&p!=window;p=p.Parent)ancestors.Add(p);
                                    foreach(var page in ancestors.OfType<TabPage>().Reverse())((TabControl)page.Parent).SelectedTab=page;
                                    window.PerformLayout();
                                    foreach(var panel in ancestors.OfType<ScrollableControl>().Where(p=>p.AutoScroll))panel.ScrollControlIntoView(combo);
                                    var extent=UiLocalization.ChoiceExtent(combo);
                                    Control item=combo.Parent is Panel&&combo.Parent.Controls.Count==1?combo.Parent:(Control)combo;
                                    bool overlap=item.Parent.Controls.Cast<Control>().Any(c=>c!=item&&c.Visible&&c.Bounds.IntersectsWith(item.Bounds));
                                    bool fits=WithinAncestors(combo)&&combo.Height>=extent.Height+2&&combo.Width>=extent.Width&&!overlap;
                                    if(!fits&&failures++<12)Console.WriteLine("CLIP "+language.Code+" "+points+" "+width+" "+combo.Name+" "+combo.Bounds+" parent "+combo.Parent.ClientSize+" need "+extent+" overlap "+overlap);
                                    checks++;
                                }
                            }
                        }
                        Check(checks>=32&&failures==0,"settings layout checks="+checks+" failures="+failures+" ms="+watch.ElapsedMilliseconds);
                    }
                    return 0;
                }
                if(args.Contains("--rooms-headless")){
                    var burger=Children(form).OfType<Button>().Single(x=>x.Name=="OpenSettingsMenu");
                    Check(burger.ContextMenuStrip.Items["AboutItem"].Text=="프로그램 정보"&&burger.ContextMenuStrip.Items["SettingsItem"]!=null,"hamburger settings and about");
                    Check(form.Text.StartsWith("AADesk")&&Children(form).Any(x=>x.Name=="AADeskWatermark"),"branded main and mark");
                    using(var about=new AboutDialog()){
                        Check(!about.ShowIcon,"about header uses wordmark only");
                        var values=Children(about).OfType<Label>().Where(x=>x.Name.StartsWith("AboutValue")).OrderBy(x=>x.Name).Select(x=>x.Text);
                        Check(values.SequenceEqual(new[]{"AADesk","Anywhere Access Desktop",BuildVersion.Display,"AASystem"}),"about metadata");
                        var logo=Children(about).Single(x=>x.Name=="AboutLogo");
                        using(var bmp=new Bitmap(logo.Width,logo.Height)){
                            logo.DrawToBitmap(bmp,logo.ClientRectangle);
                            Check(Enumerable.Range(5,bmp.Width-10).Any(x=>bmp.GetPixel(x,bmp.Height/2).R>bmp.GetPixel(x,bmp.Height/2).B+30),"embedded gold logo renders");
                        }
                    }
                    int stopCalls=0;
                    using(var indicator=new ShareIndicatorForm("Test",()=>stopCalls++,false)){
                        Check(indicator.MinimizeBox&&indicator.ShowInTaskbar,"indicator minimizes to visible taskbar entry");
                        Check(indicator.Text.Contains("화면만")&&!indicator.Text.Contains("키보드"),"view only status reflects actual permission");
                        var stopMethod=typeof(ShareIndicatorForm).GetMethod("RequestStop",BindingFlags.Instance|BindingFlags.NonPublic);
                        stopMethod.Invoke(indicator,null);stopMethod.Invoke(indicator,null);
                        Check(stopCalls==1&&!indicator.Controls.Find("StopActiveShare",true).Single().Enabled,"stop command is idempotent");
                    }
                    using(var controlIndicator=new ShareIndicatorForm("Test",()=>stopCalls++,true)){
                        Check(controlIndicator.Text.Contains("키보드"),"control indicator identifies input sharing");
                        controlIndicator.Dismiss();
                        Check(stopCalls==1,"dismiss does not repeat stop");
                    }
                    var settingsWindow=Field<SettingsDialog>(form,"settingsDialog");
                    var sections=Children(settingsWindow).OfType<TabControl>().Single(x=>x.Name=="ExperienceSections");
                    Check(sections.Multiline&&sections.TabPages.Count==4,"four responsive settings sections");
                    using(var sample=new TabControl()){
                        var panel=(FlowLayoutPanel)typeof(MainForm).GetMethod("ExperienceSection",BindingFlags.Instance|BindingFlags.NonPublic)
                            .Invoke(form,new object[]{sample,"Sample","Layout"});
                        panel.Dock=DockStyle.None;panel.Size=new Size(350,400);
                        var caption=new Label{Text=string.Concat(Enumerable.Repeat("화면 공유 설정 테스트 ",10))};
                        var dropdown=new ComboBox();panel.Controls.Add(caption);panel.Controls.Add(dropdown);
                        foreach(float points in new[]{10f,15f}){
                            panel.Font=new Font("Segoe UI",points);panel.PerformLayout();
                            Check(caption.Height>=panel.Font.Height*2&&caption.Width==dropdown.Width&&dropdown.Width<panel.Width,
                                "wrapped caption and bounded dropdown "+points);
                        }
                    }
                    var navigation=Field<TabControl>(form,"mainUiTabs");
                    UiLocalization.Apply(form);UiLocalization.Apply(settingsWindow);
                    Check(navigation.Multiline&&sections.Multiline&&(SystemInformation.HighContrast||navigation.DrawMode==TabDrawMode.OwnerDrawFixed&&sections.DrawMode==TabDrawMode.OwnerDrawFixed),"shared tab style");
                    var selectors=Children(form).Concat(Children(settingsWindow)).OfType<ComboBox>().ToArray();
                    Check(selectors.Length>=8&&selectors.All(c=>c.ItemHeight>=UiLocalization.ChoiceExtent(c).Height),"all selector item heights");
                    foreach(var c in selectors.Where(c=>c.Name.StartsWith("Room")||c.Name=="UiTheme"||c.Name=="ServerRole")){
                        Check(c.Width>=UiLocalization.ChoiceExtent(c).Width,"closed selector fits "+c.Name);
                    }
                    Check(navigation.TabPages[1].Text=="연결 관리","plain language connection tab");
                    UiTheme.Apply(form,true);
                    var join=Field<Button>(form,"joinLobby");
                    var leave=Field<Button>(form,"leaveLobby");
                    var view=Field<Button>(form,"viewLobby");
                    Check(join is SoftButton&&join.ForeColor.G>join.ForeColor.B,"green join");
                    Check(leave.ForeColor.R>leave.ForeColor.G&&view.ForeColor.B>view.ForeColor.G,"red exit and blue view");
                    UiTheme.Apply(form,false);
                    Check(join.ForeColor==UiTheme.Foreground(false),"light theme restored");
                    Check(navigation.TabPages.Count==3&&navigation.TabPages[0].Name=="HomePage"&&navigation.TabPages[1].Name=="SessionManagementPage"&&navigation.TabPages[2].Name=="RoomsPage","ID first, rooms third");
                    Check(Field<TextBox>(form,"lobbyPassword").UseSystemPasswordChar&&!Field<CheckBox>(form,"lobbyAuto").Checked&&!Field<CheckBox>(form,"lobbyRemember").Checked,"masked, opt-in remember and rejoin");
                    Check(!Field<Button>(form,"joinLobby").Enabled&&!Field<Button>(form,"controlLobby").Enabled&&!Field<Button>(form,"trustLobby").Enabled,"missing trust anchor fails closed");
                    using(var fresh=new MainForm(Path.Combine(dir,"fresh.json"),settings,new DirectoryBootstrap("https://localhost:8443",new string('A',64),"test"))){
                        Check(Field<Button>(fresh,"joinLobby").Enabled&&Field<Button>(fresh,"createLobby").Enabled,"room buttons ready without enrollment");
                        Check(RoomRoster.ValidName(Field<TextBox>(fresh,"lobbyNick").Text)&&!Field<CheckBox>(fresh,"editNickname").Checked,"automatic nickname");
                        Check(!Field<Button>(fresh,"controlLobby").Enabled,"no control before approval");
                        var remotePassword=Field<TextBox>(fresh,"targetPasswordBox");
                        var send=Field<Button>(fresh,"requestButton");
                        Check(remotePassword.Enabled&&remotePassword.UseSystemPasswordChar&&Field<TextBox>(fresh,"targetBox").Enabled,"ID and masked password editable before registration");
                        Check(!send.Enabled&&Field<Button>(fresh,"idSetupButton").Enabled,"unregistered: setup instead of sending");
                        Action<string,object> set=(name,value)=>typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(fresh,value);
                        Action sync=()=>typeof(MainForm).GetMethod("RefreshIdConnection",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(fresh,null);
                        set("client",new ControlPlaneClient(null));set("registrationVerified",true);set("passwordSynchronized",false);
                        remotePassword.Text="test-only";sync();
                        Check(send.Enabled&&remotePassword.Enabled,"incoming password sync does not gate outbound connection");
                        set("passwordPollBusy",true);set("lifecycleBusy",true);sync();
                        Check(send.Enabled&&remotePassword.Enabled&&remotePassword.Text=="test-only","background refresh preserves typing");
                        set("passwordPollBusy",false);set("lifecycleBusy",false);set("roomId","test-room");sync();
                        Check(!send.Enabled&&!remotePassword.Enabled&&remotePassword.Text=="","room isolates ID requests");
                        set("roomId",null);sync();
                        Check(send.Enabled&&remotePassword.Enabled,"ID request restored after room exit");
                        set("registrationVerified",false);set("client",null);sync();
                        Check(!send.Enabled,"lost registration blocks requests");
                    }
                    string sampleRoomId=new string('A',32);
                    var encoded=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{roomId=sampleRoomId,name="테스트",peers=new[]{new{deviceId="1234567890",nickname="가"},new{deviceId="2345678901",nickname="나"}}});
                    var roster=RoomRoster.Parse(encoded,"1234567890","테스트",sampleRoomId);
                    Check(roster.peers.Length==2&&roster.peers[0].Self&&!roster.peers[1].Self,"roster identity");
                    var install=typeof(MainForm).GetMethod("InstallRoster",BindingFlags.Instance|BindingFlags.NonPublic);
                    var list=Field<ListBox>(form,"lobbyPeers");
                    install.Invoke(form,new object[]{roster});
                    Check(list.SelectedIndex==1&&Field<Button>(form,"leaveLobby").Parent.Parent==Field<TableLayoutPanel>(form,"roomMembers"),"sole remote selected and exit on roster");
                    int changes=0;list.SelectedIndexChanged+=(s,e)=>changes++;
                    install.Invoke(form,new object[]{roster});
                    Check(changes==0,"heartbeat keeps selection without rebuilding");
                    install.Invoke(form,new object[]{RoomRoster.Parse(encoded.Replace("2345678901","3456789012"),"1234567890","테스트",sampleRoomId)});
                    Check(list.SelectedIndex==-1&&!Field<Button>(form,"controlLobby").Enabled,"replacement never inherits selection");
                    Field<ComboBox>(form,"roomSize").SelectedIndex=1;
                    Check(Field<ComboBox>(form,"sizeChoice").SelectedIndex==1,"720p cap mirrored");
                    var fps=Field<ComboBox>(form,"roomFps");
                    fps.SelectedIndex=3;
                    Check(Field<ComboBox>(form,"fpsChoice").SelectedIndex==3,"room mirrors 30fps cap");
                    Field<ComboBox>(form,"fpsChoice").SelectedIndex=0;
                    Check(fps.SelectedIndex==0,"settings mirror auto cap");
                    var quality=Field<ComboBox>(form,"roomQuality");
                    quality.SelectedIndex=2;
                    Check(Field<ComboBox>(form,"qualityChoice").SelectedIndex==2,"room speed preference applied");
                    Field<ComboBox>(form,"qualityChoice").SelectedIndex=0;
                    Check(quality.SelectedIndex==0,"auto preference mirrors back");
                    typeof(MainForm).GetMethod("ResetRoomLocal",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,null);
                    Check(list.Items.Count==0&&!Field<Button>(form,"viewLobby").Enabled,"leave resets roster");
                    foreach(var bad in new[]{encoded.Replace(sampleRoomId,new string('B',32)),encoded.Replace("2345678901","1234567890"),encoded.Replace("1234567890","9876543210")}){
                        bool refusedRoom=false;try{RoomRoster.Parse(bad,"1234567890","테스트",sampleRoomId);}catch(InvalidDataException){refusedRoom=true;}
                        Check(refusedRoom,"reject stale sampleRoomId, duplicate identity, or missing self");
                    }
                    var file=Path.Combine(dir,"sampleRoomId.dpapi");
                    var pref=new RoomProfile{Binding="test-binding",Name="테스트",Nickname="가",RoomId=sampleRoomId,Password="synthetic-sampleRoomId-value",Auto=true};
                    pref.Save(file);
                    Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(pref.Password)&&RoomProfile.Load(file,pref.Binding).Auto,"encrypted preference round trip");
                    Check(RoomProfile.Load(file,"other-binding")==null,"no replay on different registration");
                    new RoomProfile().Save(file);
                    Check(RoomProfile.Load(file,pref.Binding)==null,"forget profile");
                    using(var consent=new ConnectionConsentForm(sampleRoomId,"2345678901")){
                        consent.DescribeRoom("나",true);
                        Check(Children(consent).OfType<Button>().Any(x=>x.Name=="ApproveConnection"&&x.Text==catalogs["ko"]["room39"]&&x.Text.Contains("보기만")),"view-only consent");
                    }
                    var cp=new ControlPlaneClient(null);
                    var parser=typeof(ControlPlaneClient).GetMethod("ParseSessionList",BindingFlags.Instance|BindingFlags.NonPublic);
                    string rows=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{sessions=new[]{new{
                        sessionId=sampleRoomId,initiatorDeviceId="1234567890",targetDeviceId="2345678901",status="Pending",
                        createdAt="2026-12-16T22:00:00Z",authorizationKind="manual",authorizationRevision=0,runtimeEpoch=(string)null,autoApprovalEligible=false,roomMode="view"}}});
                    var parsed=(List<SessionItem>)parser.Invoke(cp,new object[]{rows,true});
                    Check(parsed.Single().RoomMode=="view"&&!parsed[0].AutoApprovalEligible,"view session parses with no password grant");
                    bool invalidMode=false;
                    try{parser.Invoke(cp,new object[]{rows.Replace("view","invalid"),true});}catch(TargetInvocationException ex){invalidMode=ex.InnerException is InvalidDataException;}
                    Check(invalidMode,"unknown room mode rejected");
                    foreach(var language in UiLocalization.Languages){
                        UiLocalization.Select(language.Code,false);
                        UiLocalization.Apply(form);
                        Check(navigation.TabPages[2].Text==catalogs[language.Code]["room0"],"rooms label "+language.Code);
                    }
                    Console.WriteLine("ROOM_HEADLESS_PASS "+count);return 0;
                }
                form.Show();Application.DoEvents();
                var tabs=Field<TabControl>(form,"mainUiTabs");
                var settingsTabs=Field<TabControl>(form,"settingsTabs");
                var dialog=Field<SettingsDialog>(form,"settingsDialog");
                var languages=Field<ComboBox>(form,"languageChoice");
                var themes=Field<ComboBox>(form,"themeChoice");
                var request=Field<Button>(form,"requestButton");
                var target=Field<TextBox>(form,"targetBox");
                var password=Field<TextBox>(form,"targetPasswordBox");
                Check(tabs.TabPages.Count==3&&tabs.TabPages[0].Name=="HomePage"&&tabs.TabPages[1].Name=="SessionManagementPage"&&tabs.TabPages[2].Name=="RoomsPage","room, ID and session tabs");
                Check(!Children(form).Contains(settingsTabs)&&settingsTabs.Parent!=null&&!dialog.Visible,"settings removed from main and preserved in hidden separate window");
                Check(languages.DropDownStyle==ComboBoxStyle.DropDownList&&languages.Items.Count==7&&languages.SelectedIndex==0,"language dropdown defaults to Korean");
                Check(themes.DropDownStyle==ComboBoxStyle.DropDownList&&themes.SelectedIndex==0,"theme dropdown defaults to light");
                Check(form.Text.Contains(BuildVersion.Display),"main title displays actual assembly version");
                var menu=Children(form).OfType<Button>().Single(x=>x.Name=="OpenSettingsMenu");menu.PerformClick();Application.DoEvents();
                menu.ContextMenuStrip.Items["SettingsItem"].PerformClick();menu.ContextMenuStrip.Close();Application.DoEvents();
                Check(dialog.Visible&&dialog.Owner==form,"hamburger opens owned settings window");
                Check(settingsTabs.TabPages.Count>=3,"security, server and convenience settings remain available");
                var save=Field<Button>(form,"saveInputsNowButton");
                var forget=Field<Button>(form,"forgetSavedInputsButton");
                var help=Children(dialog).OfType<Button>().Single(x=>x.Name=="HelpSavedInputs");
                int koreanWidth=save.Width;
                Check(save is SoftButton&&save.AutoSizeMode==AutoSizeMode.GrowAndShrink,"soft native buttons resize both ways");
                Check(save.Top==forget.Top&&forget.Top==help.Top,"saved actions share one aligned row");
                using(var probeForm=new Form()){
                    var probe=new SoftButton{Text="Probe",Size=new Size(100,40)};probeForm.Controls.Add(probe);UiTheme.Apply(probeForm,false);probeForm.Show();Application.DoEvents();
                    int clicks=0;probe.Click+=(s,e)=>clicks++;probe.PerformClick();probe.Enabled=false;probe.PerformClick();
                    Check(clicks==1,"soft buttons retain click and disabled semantics");probe.Enabled=true;probe.Focus();
                    typeof(SoftButton).GetMethod("OnKeyDown",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(probe,new object[]{new KeyEventArgs(Keys.Space)});
                    Check(Field<bool>(probe,"pressed"),"space key displays pressed state");
                    typeof(SoftButton).GetMethod("OnKeyUp",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(probe,new object[]{new KeyEventArgs(Keys.Space)});
                    Check(!Field<bool>(probe,"pressed")&&probe.Focused&&probe.Region==null,"key release retains focus and rectangular accessible hit area");
                    using(var bitmap=new Bitmap(probe.Width,probe.Height)){probe.DrawToBitmap(bitmap,probe.ClientRectangle);Check(bitmap.GetPixel(0,0).ToArgb()==probeForm.BackColor.ToArgb()&&bitmap.GetPixel(50,5).ToArgb()!=probeForm.BackColor.ToArgb(),"rounded surface leaves soft outer corners");}
                    probeForm.Close();
                }
                target.Text="1234567890";password.Text="private-test-value";
                var ownerName=Field<TextBox>(form,"currentDisplay");var aliasBox=Field<TextBox>(form,"publishedAlias");
                typeof(MainForm).GetMethod("ApplyOwnerSettings",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,new object[]{new Dictionary<string,object>{{"displayName","설정"},{"joinPasswordConfigured",true}}});
                var profile=ServerProfile.Parse("{\"Version\":1,\"Name\":\"fixture\",\"RendezvousUrl\":\"https://localhost:8443\",\"RelayUrl\":\"https://localhost:8443\",\"CertificateSha256\":\""+new string('A',64)+"\"}");
                typeof(MainForm).GetMethod("SetVerifiedAlias",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,new object[]{"미확인",profile});
                var room=new OwnerRoomInfo{ServerId="room-test",ServerIds=new List<string>{"room-test"},JoinPasswordConfigured=true,SelfPublishEnabled=true};
                typeof(MainForm).GetMethod("ApplyRoom",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,new object[]{room,profile,null,"서버에서 확인한 현재 상태입니다."});

                for(int i=0;i<(quick?2:7);i++){
                    var step=Stopwatch.StartNew();languages.SelectedIndex=i;Application.DoEvents();Console.WriteLine("TIMING language="+i+" ms="+step.ElapsedMilliseconds);
                    Check(WithinAncestors(save)&&WithinAncestors(forget)&&WithinAncestors(help),"settings actions stay inside their containers "+i);
                    Check(save.Top==forget.Top&&forget.Top==help.Top,"settings action baselines remain aligned "+i);
                    Check(UiLocalization.Language==UiLocalization.Languages[i].Code,"dropdown applies language immediately "+i);
                    Check(request.Text==UiLocalization.Text("연결 요청"),"existing main button refreshes "+i);
                    Check(WithinAncestors(menu),"hamburger is inside every ancestor viewport "+i);
                    Check(WithinAncestors(request),"connection action is inside every ancestor viewport "+i);
                    Check(Field<TextBox>(form,"deviceBox").Text==UiLocalization.Text("(미등록)"),"unregistered placeholder translates without treating it as an ID "+i);
                    Check(target.Text=="1234567890"&&password.Text=="private-test-value","identifiers and passwords never translated "+i);
                    Check(ownerName.Text=="설정"&&aliasBox.Text=="미확인","server-provided names matching translation keys remain unchanged "+i);
                    Check(Field<TextBox>(form,"roomStatusBox").Text.StartsWith(UiLocalization.Text("서버에서 확인한 현재 상태입니다.")),"open owner summary rerenders without another server request "+i);
                    step.Restart();themes.SelectedIndex=1;Application.DoEvents();Console.WriteLine("TIMING dark="+i+" ms="+step.ElapsedMilliseconds);
                    Check(form.BackColor==UiTheme.Background(true)&&dialog.BackColor==UiTheme.Background(true),"dark theme applies to both open windows "+i);
                    step.Restart();themes.SelectedIndex=0;Application.DoEvents();Console.WriteLine("TIMING light="+i+" ms="+step.ElapsedMilliseconds);
                    Check(form.BackColor==UiTheme.Background(false)&&dialog.BackColor==UiTheme.Background(false),"light theme restores both windows "+i);
                    var reloaded=new UserExperienceOptions(Path.Combine(dir,"experience.json"));
                    Check(reloaded.Language==UiLocalization.Languages[i].Code&&!reloaded.Dark,"language and theme persist together "+i);
                }
                languages.SelectedIndex=0;themes.SelectedIndex=0;Application.DoEvents();
                Check(save.Width==koreanWidth,"long translations do not leave Korean buttons stretched");
                var originalFont=dialog.Font;var originalSize=dialog.ClientSize;
                dialog.ClientSize=new Size(624,441);dialog.Font=new Font(originalFont.FontFamily,originalFont.Size*1.5f);Application.DoEvents();
                Check(WithinAncestors(save)&&WithinAncestors(forget)&&WithinAncestors(help),"settings action layout fits minimum window with 150 percent font");
                dialog.Font=originalFont;dialog.ClientSize=originalSize;Application.DoEvents();
                form.ClientSize=new Size(760,620);form.PerformLayout();Application.DoEvents();
                Check(menu.Visible&&menu.Bounds.Width>0&&menu.FindForm()==form,"hamburger remains reachable at minimum size");
                Check(tabs.ClientSize.Width>500&&tabs.ClientSize.Height>200,"main content remains usable at minimum size");
                Paint(form,Path.Combine(dir,"main-light-ko.png"));Paint(dialog,Path.Combine(dir,"settings-light-ko.png"));
                themes.SelectedIndex=1;languages.SelectedIndex=1;Application.DoEvents();
                Paint(form,Path.Combine(dir,"main-dark-en.png"));Paint(dialog,Path.Combine(dir,"settings-dark-en.png"));
                Check(Directory.GetFiles(dir,"*.png").Length==4,"four owned-window light/dark renders produced");
                languages.SelectedIndex=0;themes.SelectedIndex=0;Application.DoEvents();
                for(int page=0;page<settingsTabs.TabPages.Count;page++){settingsTabs.SelectedIndex=page;Application.DoEvents();Paint(dialog,Path.Combine(dir,"settings-page-"+page+".png"));}
                settingsTabs.SelectedTab=Field<TabPage>(form,"serverPage");Field<ComboBox>(form,"roleBox").SelectedIndex=1;Application.DoEvents();
                Paint(dialog,Path.Combine(dir,"settings-host.png"));
                Field<TabControl>(form,"hostTabs").SelectedIndex=1;Application.DoEvents();
                var hostLoad=Field<Button>(form,"hostLoadButton");var keyHelp=Children(dialog).OfType<Button>().Single(x=>x.Name=="HelpOwnerKey");
                Check(WithinAncestors(hostLoad)&&WithinAncestors(keyHelp),"owner authentication buttons no longer clip in fixed-height row");
                Check(hostLoad.Height>=hostLoad.GetPreferredSize(Size.Empty).Height,"owner authentication action has full preferred height");
                var auth=Children(dialog).OfType<TableLayoutPanel>().Single(x=>x.Name=="OwnerAuthentication");
                var actions=Children(dialog).OfType<FlowLayoutPanel>().Single(x=>x.Name=="OwnerAuthenticationActions");
                Check(auth.GetRowHeights()[1]==actions.GetPreferredSize(new Size(actions.ClientSize.Width,0)).Height,"authentication row has no phantom wrapped blank space");
                dialog.ClientSize=new Size(624,441);
                foreach(int language in new[]{1,4,6}){languages.SelectedIndex=language;Application.DoEvents();Check(WithinAncestors(hostLoad)&&WithinAncestors(keyHelp),"owner actions fit minimum window in language "+language);}
                languages.SelectedIndex=0;dialog.ClientSize=originalSize;Application.DoEvents();
                Paint(dialog,Path.Combine(dir,"settings-host-owner.png"));
                var close=Children(dialog).OfType<Button>().Single(x=>x.Name=="CloseSettings");
                Check(ReferenceEquals(dialog.CancelButton,close)&&close.DialogResult==DialogResult.Cancel,"settings keep native Escape/Cancel contract");
                typeof(Form).GetMethod("ProcessDialogKey",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(dialog,new object[]{Keys.Escape});Application.DoEvents();
                Check(!dialog.Visible&&!dialog.IsDisposed,"Escape hides settings without destroying controls");
                password.Clear();target.Clear();form.Close();Application.DoEvents();
            }
            string legacy=Path.Combine(dir,"legacy.json");File.WriteAllText(legacy,"{\"version\":1,\"quality\":0,\"peers\":\"[]\"}");
            var old=new UserExperienceOptions(legacy);Check(old.Language=="ko"&&!old.Dark&&old.Warning==null,"version one options migrate without losing existing defaults");
            old.SetAppearance("fr",true);var migrated=new UserExperienceOptions(legacy);Check(migrated.Language=="fr"&&migrated.Dark,"legacy options safely save new appearance schema");
            string invalid=Path.Combine(dir,"invalid.json");File.WriteAllText(invalid,"{\"broken\":true}");var broken=new UserExperienceOptions(invalid);bool refused=false;try{broken.SetAppearance("en",true);}catch(InvalidDataException){refused=true;}
            Check(refused&&File.ReadAllText(invalid)=="{\"broken\":true}","invalid original options are never overwritten");
            UiLocalization.Select("ko",false);
            Console.WriteLine("RENDERS "+dir);Console.WriteLine("PASS total="+count+" elapsedMs="+watch.ElapsedMilliseconds);return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{deadline.Dispose();}
    }
}
