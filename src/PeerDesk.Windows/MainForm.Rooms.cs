using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PeerDesk.Windows
{
    internal sealed partial class MainForm
    {
        private readonly TabPage roomPage=new TabPage { Name="RoomsPage" };
        private readonly TextBox lobbyName=new TextBox { Name="RoomName",MaxLength=24 };
        private readonly TextBox lobbyNick=new TextBox { Name="RoomNickname",MaxLength=24 };
        private readonly TextBox lobbyPassword=new TextBox { Name="RoomPassword",MaxLength=128,UseSystemPasswordChar=true };
        private readonly CheckBox lobbyRemember=new CheckBox { Name="RememberRoom",AutoSize=true };
        private readonly CheckBox lobbyAuto=new CheckBox { Name="AutoJoinRoom",AutoSize=true };
        private readonly CheckBox acceptRoomRequests=new CheckBox { Name="AcceptRoomRequests",AutoSize=true,Checked=true };
        private readonly ListBox lobbyPeers=new ListBox { Name="RoomPeers",Dock=DockStyle.Fill,IntegralHeight=false,Font=new Font("Malgun Gothic",12) };
        private readonly Label lobbyStatus=new Label { Name="RoomStatus",AutoSize=true,MaximumSize=new Size(620,0),Padding=new Padding(8) };
        private readonly Label lobbyTitle=new Label { AutoSize=true,Padding=new Padding(6),Font=new Font("Malgun Gothic",11,FontStyle.Bold) };
        private readonly System.Windows.Forms.Timer lobbyTimer=new System.Windows.Forms.Timer{Interval=10000};
        private readonly Stopwatch lobbyAge=new Stopwatch();
        private Button createLobby,joinLobby,leaveLobby,viewLobby,controlLobby,trustLobby,forgetLobby;
        private readonly CheckBox editNickname=new CheckBox{AutoSize=true};
        private TableLayoutPanel roomMembers;
        private Control roomEntry;
        private readonly ComboBox roomQuality=new ComboBox{Name="RoomQuality",DropDownStyle=ComboBoxStyle.DropDownList,Width=270};
        private Button roomStop;
        private Button roomSettingsMenu;
        private bool IsRoomGuest {get{return client!=null&&client.RoomGuest;}}
        private string roomId,roomPreferencePath,roomBindingKey;
        private bool roomBusy,roomPulseBusy;
        private int roomEpoch;
        private readonly Dictionary<string,string> lobbyApprovals=new Dictionary<string,string>();
        private readonly HashSet<string> automaticRoomSessions=new HashSet<string>();
        private RoomPeer SelectedRoomPeer {get{return lobbyPeers.SelectedItem as RoomPeer;}}
        private string RoomModeOf(string sid){var s=known.FirstOrDefault(x=>x.SessionId==sid);return s==null?null:s.RoomMode;}
        private string RoomPeerName(string id){var p=lobbyPeers.Items.Cast<RoomPeer>().FirstOrDefault(x=>x.deviceId==id);return p==null?"":p.nickname;}
        private string RoomBinding {get{return client==null?null:ClientBinding(client)+"\n"+client.DeviceId;}}
        private bool RoomLive {get{return roomId!=null&&registrationVerified&&roomBindingKey==RoomBinding&&lobbyAge.IsRunning&&lobbyAge.ElapsedMilliseconds<35000;}}
        private static Button RoomButton(string name,string label,Action click)
        {
            var b=Button(UiLocalization.Text(label),click);b.Name=name;return b;
        }
        private void InitializeRoomPage()
        {
            UiLocalization.Bind(roomPage,"공유방");
            UiLocalization.Bind(homePage,"ID로 연결");
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(8)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var entry=Card(UiLocalization.Text("공유방 만들기 또는 참가"));
            lobbyNick.Text="PC-"+Guid.NewGuid().ToString("N").Substring(0,6);
            lobbyNick.Visible=false;
            UiLocalization.Bind(editNickname,"닉네임");
            editNickname.CheckedChanged+=(s,e)=>lobbyNick.Visible=editNickname.Checked;
            entry.Controls.Add(Caption(UiLocalization.Text("방 이름")));entry.Controls.Add(lobbyName);
            entry.Controls.Add(Caption(UiLocalization.Text("방 비밀번호 (8~128자)")));entry.Controls.Add(lobbyPassword);
            UiLocalization.Bind(lobbyRemember,"이 PC에 방 정보 저장");
            UiLocalization.Bind(lobbyAuto,"시작할 때 자동 참가");

            lobbyName.TextChanged+=(s,e)=>{if(roomId==null&&!roomBusy&&lobbyRemember.Checked)lobbyPassword.Clear();};
            lobbyRemember.CheckedChanged+=(s,e)=>{if(!lobbyRemember.Checked)lobbyAuto.Checked=false;RefreshRoomControls();};
            createLobby=RoomButton("CreateRoom","방 만들기",()=>EnterLobby(true,null));
            joinLobby=RoomButton("JoinRoom","참가하기",()=>EnterLobby(false,null));
            leaveLobby=RoomButton("LeaveRoom","방 나가기",LeaveLobby);
            forgetLobby=RoomButton("ForgetRoom","저장한 방 정보 삭제",ForgetLobby);
            entry.Controls.Add(HelpRow(joinLobby,createLobby));
            lobbyName.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;lobbyPassword.Focus();}};
            entry.Controls.Add(editNickname);entry.Controls.Add(lobbyNick);
            entry.Controls.Add(lobbyRemember);entry.Controls.Add(lobbyAuto);entry.Controls.Add(forgetLobby);
            lobbyPassword.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter&&joinLobby.Enabled){e.SuppressKeyPress=true;joinLobby.PerformClick();}};
            entry.Controls.Add(Caption(UiLocalization.Text("모두 나가면 방이 닫힙니다.")));
            var body=new Panel{Dock=DockStyle.Fill};
            layout.Controls.Add(body,0,0);
            roomEntry=entry.Parent;
            body.Controls.Add(roomEntry);
            body.Resize+=(s,e)=>{
                int inset=Math.Max(0,(body.ClientSize.Width-(int)(Font.Height*27))/2);
                roomEntry.Padding=new Padding(16+inset,12,16+inset,12);
            };
            var peers=roomMembers=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),Margin=new Padding(6),ColumnCount=1,RowCount=5};
            peers.RowStyles.Add(new RowStyle(SizeType.AutoSize));peers.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            peers.RowStyles.Add(new RowStyle(SizeType.AutoSize));peers.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            UiLocalization.Bind(lobbyTitle,"참가자");
            peers.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            peers.Controls.Add(HelpRow(lobbyTitle,leaveLobby),0,0);peers.Controls.Add(lobbyPeers,0,1);
            viewLobby=RoomButton("RoomView","화면 보기",()=>RequestLobby("view"));
            controlLobby=RoomButton("RoomControl","원격 제어",()=>RequestLobby("control"));
            trustLobby=RoomButton("RoomTrust","자동 승인 켜기",ToggleRoomApproval);
            roomStop=RoomButton("RoomStop","화면 공유 중지",StopShare);
            roomStop.Visible=false;
            peers.Controls.Add(HelpRow(viewLobby,controlLobby,roomStop),0,2);
            UiLocalization.Bind(acceptRoomRequests,"새 연결 요청 허용");
            acceptRoomRequests.CheckedChanged+=(s,e)=>{
                if(!acceptRoomRequests.Checked)lobbyApprovals.Clear();
                RefreshRoomControls();
            };
            peers.Controls.Add(HelpRow(acceptRoomRequests,trustLobby),0,3);
            lobbyPeers.SelectedIndexChanged+=(s,e)=>RefreshRoomControls();
            roomQuality.Items.AddRange(qualityChoice.Items.Cast<object>().ToArray());
            roomQuality.SelectedIndex=qualityChoice.SelectedIndex;
            roomQuality.SelectedIndexChanged+=(s,e)=>{
                if(!qualityUiLoading&&roomQuality.SelectedIndex>=0){
                    qualityChoice.SelectedIndex=roomQuality.SelectedIndex;
                    roomQuality.SelectedIndex=qualityChoice.SelectedIndex;
                    if(experienceWarning.Text.Length>0)lobbyStatus.Text=experienceWarning.Text;
                }
            };
            qualityChoice.SelectedIndexChanged+=(s,e)=>roomQuality.SelectedIndex=qualityChoice.SelectedIndex;
            peers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            peers.AutoScroll=true;lobbyPeers.MinimumSize=new Size(0,90);
            var options=new FlowLayoutPanel{Name="RoomDisplayOptions",Dock=DockStyle.Top,AutoSize=true,
                AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty};
            var choices=new[]{roomQuality,roomFps,roomSize};
            var titles=new[]{"내 화면 공유 화질","프레임 상한","해상도"};
            for(int i=0;i<choices.Length;i++){
                var group=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,
                    AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=new Padding(0,0,8,4)};
                group.Controls.Add(Caption(UiLocalization.Text(titles[i])));
                choices[i].Width=i==0?210:148;
                group.Controls.Add(choices[i]);options.Controls.Add(group);
            }
            peers.Controls.Add(options,0,4);
            body.Controls.Add(peers);layout.Controls.Add(lobbyStatus,0,1);
            roomPage.Controls.Add(layout);
            lobbyTimer.Tick+=async(s,e)=>await PulseRoomAsync();
            FormClosed+=(s,e)=>{roomEpoch++;lobbyTimer.Stop();lobbyTimer.Dispose();};
        }

        private void RefreshRoomControls()
        {
            if(trustLobby==null||IsDisposed||shutdownBusy)return;
            bool registered=registrationVerified&&client!=null;
            bool ready=(registered||directoryBootstrap!=null)&&!lifecycleBusy&&!roomBusy&&!shutdownBusy;
            bool inRoom=roomId!=null;
            roomStop.Visible=inRoom&&sharing!=null&&sharing.IsRunning;
            if(roomSettingsMenu!=null)roomSettingsMenu.Enabled=!shutdownBusy;
            roomMembers.Visible=inRoom;
            roomEntry.Visible=!inRoom;
            leaveLobby.Visible=inRoom;
            createLobby.Visible=joinLobby.Visible=!inRoom;
            editNickname.Enabled=ready&&!inRoom;
            lobbyRemember.Visible=forgetLobby.Visible=registered&&!IsRoomGuest;
            lobbyAuto.Visible=lobbyRemember.Checked&&registered&&!IsRoomGuest;
            if(!registered&&!lifecycleBusy&&directoryBootstrap==null)
                UiLocalization.Bind(lobbyStatus,"공유방에 연결할 수 없습니다. 인터넷 연결을 확인하세요.");

            createLobby.Enabled=joinLobby.Enabled=ready&&!inRoom;
            lobbyName.Enabled=lobbyNick.Enabled=lobbyPassword.Enabled=lobbyRemember.Enabled=ready&&!inRoom;
            lobbyAuto.Enabled=ready&&!inRoom&&lobbyRemember.Checked;
            forgetLobby.Enabled=ready&&!inRoom;
            leaveLobby.Enabled=ready&&inRoom;
            var peer=SelectedRoomPeer;
            bool selected=ready&&RoomLive&&peer!=null&&!peer.Self;
            viewLobby.Enabled=controlLobby.Enabled=selected&&sharing==null&&(viewer==null||viewer.IsDisposed);
            trustLobby.Enabled=selected&&acceptRoomRequests.Checked;
            UiLocalization.Bind(trustLobby,peer!=null&&lobbyApprovals.ContainsKey(peer.deviceId)?"자동 승인 끄기":"자동 승인 켜기");
            RefreshIdConnection();
        }
        private void InstallRoster(RoomRoster roster)
        {
            var selected=SelectedRoomPeer;
            roomId=roster.roomId;roomBindingKey=RoomBinding;lobbyAge.Restart();
            foreach(var id in lobbyApprovals.Keys.ToArray())if(!roster.peers.Any(p=>p.deviceId==id))lobbyApprovals.Remove(id);
            var ordered=roster.peers.OrderByDescending(x=>x.Self).ThenBy(x=>x.nickname).ThenBy(x=>x.deviceId).ToArray();
            bool first=lobbyPeers.Items.Count==0;
            bool previouslyAlone=lobbyPeers.Items.Count==1;
            bool changed=ordered.Length!=lobbyPeers.Items.Count||ordered.Where((p,i)=>{
                var old=(RoomPeer)lobbyPeers.Items[i];
                return p.deviceId!=old.deviceId||p.nickname!=old.nickname||p.Self!=old.Self;
            }).Any();
            if(changed){
                int top=lobbyPeers.TopIndex;
                lobbyPeers.BeginUpdate();
                try {
                    lobbyPeers.Items.Clear();
                    lobbyPeers.Items.AddRange(ordered);
                    if(selected!=null)lobbyPeers.SelectedItem=ordered.FirstOrDefault(p=>p.deviceId==selected.deviceId);
                    else if((first||previouslyAlone)&&ordered.Length==2)lobbyPeers.SelectedIndex=1;
                    if(top>0)lobbyPeers.TopIndex=Math.Min(top,ordered.Length-1);
                } finally {lobbyPeers.EndUpdate();}
            }
            UiLocalization.BindFormat(lobbyTitle,"{0}  ·  {1}대",roster.name,roster.peers.Length);
            if(first)UiLocalization.Bind(lobbyStatus,"상대 PC를 선택하세요. 처음 연결할 때는 상대방의 승인이 필요합니다.");
            RefreshRoomControls();
        }
        private void ResetRoomLocal()
        {
            ++roomEpoch;
            lobbyTimer.Stop();lobbyAge.Reset();roomId=null;roomBindingKey=null;
            lobbyApprovals.Clear();
            automaticRoomSessions.Clear();
            foreach(var item in known.Where(x=>x.RoomMode!=null&&IsLive(x.Status)).ToArray())DropAuthority(item.SessionId);
            lobbyPeers.Items.Clear();lobbyPassword.Clear();
            if(!registrationVerified){
                lobbyRemember.Checked=false;lobbyName.Clear();lobbyNick.Text="PC-"+Guid.NewGuid().ToString("N").Substring(0,6);
            }
            if(IsRoomGuest){
                InvalidateAutomation();
                client=null;registrationVerified=false;
                known.Clear();sessions.Items.Clear();promptedSessions.Clear();
            }
            UiLocalization.Bind(lobbyTitle,"참가자");
            RefreshRoomControls();
        }
        private bool CurrentRoomCall(ControlPlaneClient c,int epoch)
        {return !IsDisposed&&!shutdownBusy&&epoch==roomEpoch&&registrationVerified&&ReferenceEquals(client,c);}
        private void LobbyError(Exception error)
        {
            var ex=error as InvalidOperationException;
            int code=ex==null?0:ControlPlaneClient.HttpStatus(ex);
            UiLocalization.Bind(lobbyStatus,code==404?"공유방을 쓰려면 서버를 업데이트하세요.":
                code==403?"방 이름과 비밀번호를 확인하세요. 이미 닫힌 방일 수도 있습니다.":
                code==409?"이미 쓰는 방 이름이나 닉네임이거나, 연결 요청이 진행 중입니다.":
                code==429?"요청이 많습니다. 잠시 후 다시 시도하세요.":"공유방에 연결할 수 없습니다. 인터넷 연결을 확인하세요.");
        }
        private async void EnterLobby(bool create,string expectedId)
        {
            if(roomBusy||roomId!=null||lifecycleBusy||shutdownBusy)return;
            bool guest=!registrationVerified;
            if(guest?directoryBootstrap==null:client==null)return;
            var c=client;int epoch=++roomEpoch;
            string name=lobbyName.Text.Trim(),nickname=lobbyNick.Text.Trim(),password=lobbyPassword.Text;
            if(nickname.Length==0)nickname="PC-"+Guid.NewGuid().ToString("N").Substring(0,6);
            if(!RoomRoster.ValidName(name)||!RoomRoster.ValidName(nickname)||String.IsNullOrWhiteSpace(password)||password.Length<8||password.Length>128){
                if(!RoomRoster.ValidName(name))lobbyName.Focus();
                else if(!RoomRoster.ValidName(nickname)){editNickname.Checked=true;lobbyNick.Focus();}
                else lobbyPassword.Focus();
                UiLocalization.Bind(lobbyStatus,"방 이름과 닉네임: 1~24자 (문자, 숫자, 공백, -, _) · 비밀번호: 8~128자");return;
            }
            if(known.Any(x=>IsLive(x.Status))||sharing!=null||viewer!=null&&!viewer.IsDisposed){
                UiLocalization.Bind(lobbyStatus,"현재 연결을 종료한 뒤 참가하세요.");return;
            }
            roomBusy=true;RefreshRoomControls();
            try{
                var entry=new {name,nickname,password,create,expectedId};
                string raw;
                if(guest){
                    directoryBootstrap.Validate();
                    string url=directoryBootstrap.RegistryUrl;
                    var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
                    var profile=ServerProfile.Parse(serializer.Serialize(new {Version=1,Name="AADesk",
                        RendezvousUrl=url,RelayUrl=url,CertificateSha256=directoryBootstrap.CertificateSha256}));
                    c=new ControlPlaneClient(profile);
                    raw=await c.JoinGuestAsync(entry,automationCancellation.Token);
                    if(IsDisposed||shutdownBusy||epoch!=roomEpoch||registrationVerified||lifecycleBusy)return;
                }else{
                    raw=await c.SendJsonAsync("POST","/api/v2/rooms/enter",entry,automationCancellation.Token);
                    if(!CurrentRoomCall(c,epoch))return;
                }
                var roster=RoomRoster.Parse(raw,c.DeviceId,name,expectedId);
                if(!roster.peers.Any(p=>p.Self&&p.nickname==nickname))throw new InvalidDataException();
                if(guest){
                    InvalidateAutomation();client=c;registrationVerified=true;
                    nextSnapshotMs=0;SetRegistered(true);
                }
                lobbyName.Text=roster.name;lobbyNick.Text=nickname;
                InstallRoster(roster);lobbyTimer.Start();
                if(guest)return;
                try{
                    if(lobbyRemember.Checked)new RoomProfile{Binding=RoomBinding,Name=roster.name,Nickname=nickname,Password=password,Auto=lobbyAuto.Checked,RoomId=roomId}.Save(roomPreferencePath);
                    else if(File.Exists(roomPreferencePath))new RoomProfile().Save(roomPreferencePath);
                }catch{UiLocalization.Bind(lobbyStatus,"방에 참가했지만 설정을 저장하지 못했습니다.");}
            }catch(Exception ex){if(!IsDisposed&&!shutdownBusy&&epoch==roomEpoch&&(guest||CurrentRoomCall(c,epoch)))LobbyError(ex);}
            finally{roomBusy=false;if(!IsDisposed&&!shutdownBusy){lobbyPassword.Clear();RefreshRoomControls();}}
        }
        private void RestoreRoom()
        {
            try{
                var p=RoomProfile.Load(roomPreferencePath,RoomBinding);
                if(p==null)return;
                lobbyName.Text=p.Name;lobbyNick.Text=p.Nickname;lobbyPassword.Text=p.Password;
                lobbyRemember.Checked=true;lobbyAuto.Checked=p.Auto;
                if(p.Auto)EnterLobby(false,p.RoomId);
            }catch{UiLocalization.Bind(lobbyStatus,"저장된 방 정보를 불러올 수 없습니다.");}
        }
        private void ForgetLobby()
        {
            try{
                if(File.Exists(roomPreferencePath))new RoomProfile().Save(roomPreferencePath);
                lobbyRemember.Checked=false;lobbyNick.Clear();lobbyName.Clear();lobbyPassword.Clear();
                UiLocalization.Bind(lobbyStatus,"저장된 방 정보를 지웠습니다.");
            }catch{UiLocalization.Bind(lobbyStatus,"방 설정을 변경하지 못했습니다.");}
        }
        private async Task PulseRoomAsync()
        {
            if(roomId==null||shutdownBusy||!registrationVerified)return;
            if(!RoomLive){ResetRoomLocal();SetRegistered(registrationVerified);UiLocalization.Bind(lobbyStatus,"방 연결이 만료되었습니다.");return;}
            if(roomPulseBusy||roomBusy||lifecycleBusy)return;
            var c=client;int epoch=roomEpoch;string id=roomId;
            if(roomBindingKey!=RoomBinding){ResetRoomLocal();return;}
            roomPulseBusy=true;
            try{
                var raw=await c.SendJsonAsync("POST","/api/v2/rooms/pulse",new {roomId=id},passwordCancellation.Token);
                if(CurrentRoomCall(c,epoch))InstallRoster(RoomRoster.Parse(raw,c.DeviceId,lobbyName.Text,id));
            }catch(Exception ex){
                if(!CurrentRoomCall(c,epoch))return;
                var http=ex as InvalidOperationException;
                if(!RoomLive||http!=null&&(ControlPlaneClient.HttpStatus(http)==403||ControlPlaneClient.HttpStatus(http)==401)){ResetRoomLocal();SetRegistered(registrationVerified);}
                LobbyError(ex);
            }finally{roomPulseBusy=false;}
        }
        private async void LeaveLobby()
        {
            if(roomId==null||roomBusy||lifecycleBusy||shutdownBusy)return;
            var c=client;string id=roomId;
            roomBusy=true;ResetRoomLocal();int epoch=roomEpoch;
            try{
                RoomProfile saved=c.RoomGuest?null:RoomProfile.Load(roomPreferencePath,RoomBinding);
                if(saved!=null){
                    if(saved.Auto){saved.Auto=false;saved.Save(roomPreferencePath);}
                    lobbyPassword.Text=saved.Password;
                }
                lobbyAuto.Checked=false;
            }catch{status.Text=UiLocalization.Text("방 설정을 변경하지 못했습니다.");}
            try{
                await c.SendJsonAsync("POST","/api/v2/rooms/leave",new{roomId=id},passwordCancellation.Token);
                if(!shutdownBusy&&!IsDisposed&&roomEpoch==epoch)UiLocalization.Bind(lobbyStatus,"방에서 나왔습니다.");
            }catch(Exception ex){if(!IsDisposed&&!shutdownBusy&&roomEpoch==epoch)LobbyError(ex);}
            finally{roomBusy=false;if(!shutdownBusy&&!IsDisposed)SetRegistered(registrationVerified);}
        }
        private async void RequestLobby(string mode)
        {
            var peer=SelectedRoomPeer;
            if(!RoomLive||peer==null||peer.Self||roomBusy||lifecycleBusy||shutdownBusy)return;
            if(known.Any(x=>IsLive(x.Status))){UiLocalization.Bind(lobbyStatus,"현재 연결을 종료한 뒤 참가하세요.");return;}
            var c=client;int epoch=roomEpoch;long automation=autoEpoch;
            roomBusy=true;RefreshRoomControls();
            try{
                var item=await c.RequestRoomAsync(roomId,peer.deviceId,mode,automationCancellation.Token);
                if(!CurrentRoomCall(c,epoch)||automation!=autoEpoch||!RoomLive)return;
                Add(item);Record(item);
                autoRequest=new AutoRequest{SessionId=item.SessionId,OwnId=c.DeviceId,TargetId=peer.deviceId,Binding=ClientBinding(c),Client=c,Epoch=autoEpoch};
                status.Text=UiLocalization.Text("연결 요청을 보냈습니다. 상대의 승인을 기다립니다.");
            }catch(Exception ex){if(CurrentRoomCall(c,epoch))LobbyError(ex);}
            finally{roomBusy=false;RefreshRoomControls();}
        }
        private void ToggleRoomApproval()
        {
            var peer=SelectedRoomPeer;
            if(!RoomLive||peer==null||peer.Self)return;
            if(!lobbyApprovals.Remove(peer.deviceId)){
                string pin;
                try{pin=peerTrust.Find(client.ServerUrl,client.CertificateSha256,peer.deviceId);}catch{pin=null;}
                if(pin==null){UiLocalization.Bind(lobbyStatus,"먼저 직접 연결해 이 PC의 보안 키를 확인하세요.");return;}
                int epoch=roomEpoch;
                if(MessageBox.Show(this,peer.nickname+" · "+peer.deviceId+"\r\n"+UiLocalization.Text("이 방에 있는 동안 이 PC의 화면 보기와 원격 제어를 자동으로 허용할까요?"),UiLocalization.Text("자동 승인 켜기"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes||
                    !RoomLive||epoch!=roomEpoch||RoomPeerName(peer.deviceId)!=peer.nickname)return;
                lobbyApprovals[peer.deviceId]=pin;
            }
            RefreshRoomControls();
        }
        private bool CanAutoApproveRoom(SessionItem item)
        {
            string pin;
            if(!acceptRoomRequests.Checked||item.RoomMode==null||!RoomLive||!lobbyApprovals.TryGetValue(item.InitiatorDeviceId,out pin)||
               RoomPeerName(item.InitiatorDeviceId).Length==0)return false;
            try{return pin!=null&&pin==peerTrust.Find(client.ServerUrl,client.CertificateSha256,item.InitiatorDeviceId);}
            catch{return false;}
        }
    }
}