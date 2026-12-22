using System;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PeerDesk.Windows
{
    internal sealed partial class ViewerForm : Form
    {
        private readonly ControlPlaneClient client;
        private readonly string sessionId;
        private readonly MediaWire wire;
        private readonly PictureBox picture=new PictureBox();
        private sealed class FpsFooter:Label {
            internal FpsFooter(){
                DoubleBuffered=true;AutoSize=false;UseMnemonic=false;TextAlign=ContentAlignment.MiddleCenter;
                Name="ViewerFps";Padding=new Padding(6,2,6,2);
            }
        }
        private readonly Label state=new FpsFooter();
        private readonly Panel imageViewport=new Panel { Dock=DockStyle.Fill };
        private readonly ComboBox zoomChoice=new ComboBox{Name="ViewerZoom",DropDownStyle=ComboBoxStyle.DropDownList,Width=150};
        private bool fullScreen;private FormBorderStyle previousBorder;private FormWindowState previousWindowState;
        private readonly System.Windows.Forms.Timer pollTimer=new System.Windows.Forms.Timer();
        private CancellationTokenSource stop=new CancellationTokenSource();
        private long generation,sequence,lastSequence;
        private bool frameValid,polling,closingFinished,closingCloseQueued;
        private Task closeTask;
        private long lastMoveTick=-1000; // monotonic per-viewer time; Environment.TickCount becomes negative after ~24.9 days
        // One bounded ordered queue drained by a single pump: wire order == sequence order. Only a move directly behind
        // another pending move is coalesced (never across an edge). Overflow or an edge older than 750ms fails closed.
        private const int MaxPendingSends=32, MaxQueueAgeMs=750, StatefulMoveThrottleMs=25, LegacyMoveThrottleMs=100, HeartbeatMs=200;
        private sealed class PendingInput { public InputCommand Command; public long EnqueuedMs; }
        private readonly System.Collections.Generic.List<PendingInput> pending=new System.Collections.Generic.List<PendingInput>();
        private bool pumping, inputFailed;
        // Queue-head entries owned by the in-flight send (1 for a single send, n for a negotiated batch).
        private int inFlightCount;
        private readonly System.Collections.Generic.Queue<long> sentInputTicks=new System.Collections.Generic.Queue<long>();
        private readonly System.Diagnostics.Stopwatch queueClock=System.Diagnostics.Stopwatch.StartNew();
        // Stateful mode only when the latest frame carried X-Stateful-Input-Version: 1.
        private int statefulVersion;
        private readonly System.Collections.Generic.HashSet<int> heldKeys=new System.Collections.Generic.HashSet<int>();
        private readonly System.Collections.Generic.HashSet<int> heldButtons=new System.Collections.Generic.HashSet<int>();
        private readonly System.Windows.Forms.Timer heartbeatTimer=new System.Windows.Forms.Timer();
        private bool Stateful { get { return statefulVersion==1; } }
        // Rolling FPS over unique (generation,sequence) frames actually rendered, not GET count.
        private const int FpsWindowMs=2000;
        private long nextStats,fpsStart;
        private bool showingFps;
        internal static string FpsCaption(int samples,long elapsed){
            int span=(int)Math.Max(1000L,Math.Min((long)FpsWindowMs,elapsed));
            return ((samples*1000L+span/2)/span).ToString()+" FPS";
        }
        private void RefreshFps(){
            long now=fpsClock.ElapsedMilliseconds;
            if(!showingFps||now<nextStats||remoteEnded||inputFailed||peerFailed)return;
            nextStats=now+1000;
            while(uniqueFrameTicks.Count>0&&now-uniqueFrameTicks.Peek()>=FpsWindowMs)uniqueFrameTicks.Dequeue();
            string caption=FpsCaption(uniqueFrameTicks.Count,now-fpsStart);
            if(state.Text!=caption)state.Text=caption;
        }
        private readonly ScreenSamples displaySamples=new ScreenSamples();
        private void LogDisplayWindow(){
            if(!displaySamples.Due)return;
            var r=ImageRect();
            int w=picture.Image==null?0:picture.Image.Width,h=picture.Image==null?0:picture.Image.Height;
            displaySamples.Flush(true,diagCorrelation,DiagValue.Of(DiagKey.Direct,wire.Secure!=null&&wire.Secure.HasDirectScreen),
                DiagValue.Of(DiagKey.Width,w),DiagValue.Of(DiagKey.Height,h),
                DiagValue.Of(DiagKey.DisplayWidth,r.Width),DiagValue.Of(DiagKey.DisplayHeight,r.Height),
                DiagValue.Of(DiagKey.ScalePermille,w==0?0:r.Width*1000/w),DiagValue.Of(DiagKey.ZoomIndex,zoomChoice.SelectedIndex),
                DiagValue.Of(DiagKey.FrameValid,frameValid));
        }
        private readonly System.Collections.Generic.Queue<long> uniqueFrameTicks=new System.Collections.Generic.Queue<long>();
        private readonly System.Diagnostics.Stopwatch fpsClock=System.Diagnostics.Stopwatch.StartNew();
        // The target may still be preparing its share right after Connected: 409 is tolerated only before the first valid
        // frame and only for a bounded grace; any later 409 (or other error) stays a real authorization failure.
        private const int PreparingGraceMs=10000;
        private readonly System.Diagnostics.Stopwatch preparingWatch=new System.Diagnostics.Stopwatch();
        private bool firstFrameReceived,remoteEnded;
        internal Func<Task> SendClipboardText,SendSelectedFile;
        internal Action NetworkInterrupted;private bool networkReported;
        internal bool UserClosed {get;private set;}private bool reconnectClosing;
        internal readonly CancellationTokenSource UserIntentCancellation=new CancellationTokenSource();
        internal void CloseForReconnect(){reconnectClosing=true;Close();}
        private bool InputAllowed { get { return wire.Secure==null||(wire.Secure.Descriptor.PermissionBits&2)!=0; } }
        internal string EndReason { get; private set; }
        internal string SessionId { get { return sessionId; } }
        internal long LastFrameSequence { get { return lastSequence; } }
        internal int FrameCount { get; private set; }
        internal event Action FirstDisplay;
        internal PictureBox Display { get { return picture; } }
        // Diagnostics: correlation shared with the secure adapter; poll failures are rate-limited (first, then one per 5s).
        private readonly long diagCorrelation;private long diagPollFailures,diagLastPollLogMs=-1;private bool diagCloseLogged;
        internal long DiagCorrelation { get { return diagCorrelation; } }
        private void DiagPollFailure(Exception ex,bool preparing)
        {
            diagPollFailures++;long now=fpsClock.ElapsedMilliseconds;
            if(diagLastPollLogMs>=0&&now-diagLastPollLogMs<5000)return;
            diagLastPollLogMs=now;
            DiagnosticLog.Failure(DiagEvent.ViewerPollFailure,diagCorrelation,ex,DiagValue.Of(DiagKey.Failures,diagPollFailures),DiagValue.Of(DiagKey.Count,(long)FrameCount),
                DiagValue.Of(DiagKey.Phase,preparing),DiagValue.Of(DiagKey.ElapsedMs,preparingWatch.ElapsedMilliseconds),DiagValue.Of(DiagKey.Direct,wire.Secure!=null&&wire.Secure.HasDirectScreen));
            diagPollFailures=0;
        }

        internal ViewerForm(ControlPlaneClient control,string id,SecureSessionAdapter secure=null)
        {
            client=control;sessionId=id;wire=new MediaWire(client){Secure=secure};
            diagCorrelation=secure!=null?secure.DiagCorrelation:DiagnosticLog.NewCorrelation();
            Text=UiLocalization.Text("AADesk · 원격 화면 보기 (화면이 나타나면 입력 가능)");
            Width=900;Height=650;KeyPreview=true;
            picture.Dock=DockStyle.Fill;picture.SizeMode=PictureBoxSizeMode.Zoom;picture.BackColor=Color.Black;picture.TabStop=true;
            state.Dock=DockStyle.Bottom;state.Height=28;state.Text=UiLocalization.Text("프레임 대기 중");
            imageViewport.Controls.Add(picture);Controls.Add(imageViewport);Controls.Add(state);
            var toolbar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Padding=new Padding(4)};
            toolbar.Controls.Add(new Label{Text=UiLocalization.Text("보기 배율"),AutoSize=true,Padding=new Padding(0,8,2,0)});
            zoomChoice.Items.AddRange(new object[]{"창에 맞춤","100%","125%","150%","200%"});zoomChoice.SelectedIndex=0;toolbar.Controls.Add(zoomChoice);
            zoomChoice.SelectedIndexChanged+=(s,e)=>{ReleaseAllLocal();ApplyViewerZoom();};
            var fullscreenButton=new SoftButton{Name="ViewerFullScreen",Text=UiLocalization.Text("전체화면"),AutoSize=true};toolbar.Controls.Add(fullscreenButton);
            fullscreenButton.Click+=(s,e)=>{ReleaseAllLocal();if(!fullScreen){previousBorder=FormBorderStyle;previousWindowState=WindowState;WindowState=FormWindowState.Normal;FormBorderStyle=FormBorderStyle.None;WindowState=FormWindowState.Maximized;fullScreen=true;fullscreenButton.Text=UiLocalization.Text("돌아오기");}else{WindowState=FormWindowState.Normal;FormBorderStyle=previousBorder;WindowState=previousWindowState;fullScreen=false;fullscreenButton.Text=UiLocalization.Text("전체화면");}};
            var finish=new SoftButton{Name="ViewerStop",Text=UiLocalization.Text("연결 종료"),AutoSize=true,ForeColor=Color.DarkRed};toolbar.Controls.Add(finish);finish.Click+=(s,e)=>Close();
            var clipboardButton=new SoftButton{Name="ViewerSendText",Text=UiLocalization.Text("텍스트 보내기"),AutoSize=true,Enabled=secure!=null&&(secure.Descriptor.PermissionBits&4)!=0};
            var fileButton=new SoftButton{Name="ViewerSendFile",Text=UiLocalization.Text("파일 보내기"),AutoSize=true,Enabled=secure!=null&&(secure.Descriptor.PermissionBits&8)!=0};
            clipboardButton.Click+=async (s,e)=>await RunFeatureAction(clipboardButton,()=>SendClipboardText);
            fileButton.Click+=async (s,e)=>await RunFeatureAction(fileButton,()=>SendSelectedFile);
            var typing=new SoftButton{Name="ViewerUnicode",Text=UiLocalization.Text("한글·문자 입력"),AutoSize=true,Enabled=InputAllowed};
            typing.Click+=(s,e)=>ComposeText();
            toolbar.Controls.Add(typing);
            toolbar.Controls.Add(clipboardButton);toolbar.Controls.Add(fileButton);
            Controls.Add(toolbar);
            Action fitFooter=()=>{
                int width=Math.Max(100,ClientSize.Width-state.Padding.Horizontal-10);
                int height=state.Text.EndsWith(" FPS",StringComparison.Ordinal)?0:
                    TextRenderer.MeasureText(state.Text,state.Font,new Size(width,0),TextFormatFlags.WordBreak).Height;
                int required=Math.Max(height,state.Font.Height+4)+state.Padding.Vertical+6;
                if(state.Height!=required)state.Height=required;
            };
            state.TextChanged+=(s,e)=>fitFooter();
            ClientSizeChanged+=(s,e)=>fitFooter();FontChanged+=(s,e)=>fitFooter();fitFooter();
            pollTimer.Interval=100;pollTimer.Tick+=async (s,e)=>await PollOnce();
            Shown+=(s,e)=>{preparingWatch.Start();pollTimer.Start();
                frameSource=wire.Secure;
                if(frameSource!=null){frameSource.FrameAvailable+=QueueFrame;QueueFrame();}
                DiagnosticLog.Event(DiagEvent.ViewerStart,diagCorrelation,DiagValue.Of(DiagKey.Secure,wire.Secure!=null),DiagValue.Of(DiagKey.BindInputs,InputAllowed));};
            FormClosing+=OnClosing;
            FormClosed+=(s,e)=>{if(!polling)decoder.Dispose();displaySamples.Flush(true,diagCorrelation);if(frameSource!=null)frameSource.FrameAvailable-=QueueFrame;
                pollTimer.Stop();pollTimer.Dispose();heartbeatTimer.Stop();heartbeatTimer.Dispose();stop.Cancel();if(picture.Image!=null){picture.Image.Dispose();picture.Image=null;}stop.Dispose();};
            heartbeatTimer.Interval=HeartbeatMs;heartbeatTimer.Tick+=(s,e)=>{
                RefreshFps();
                // Only while this controller is active and something is locally held; never restores a released hold.
                if(Stateful&&frameValid&&!inputFailed&&ContainsFocus&&(heldKeys.Count+heldButtons.Count)>0)Enqueue(new InputCommand{Kind="holdHeartbeat"});
            };
            Shown+=(s,e)=>heartbeatTimer.Start();
            picture.MouseMove+=(s,e)=>{if(frameValid) SendPointer("move",e.Location,0,heldButtons.Count>0);};
            picture.MouseClick+=(s,e)=>{if(frameValid&&!Stateful) SendPointer("click",e.Location,ButtonIndex(e.Button),false);};
            picture.MouseDown+=(s,e)=>{
                if(!frameValid||!Stateful)return;
                int b=ButtonIndex(e.Button); if(b<0||heldButtons.Contains(b))return;
                picture.Focus(); picture.Capture=true;
                if(SendPointer("mouseDown",e.Location,b,false))heldButtons.Add(b);
            };
            picture.MouseUp+=(s,e)=>{
                int b=ButtonIndex(e.Button); if(b<0||!heldButtons.Remove(b))return;
                SendPointer("mouseUp",e.Location,b,true); // clamped onto the image when released outside
                if(heldButtons.Count==0)picture.Capture=false;
            };
            picture.MouseWheel+=(s,e)=>{
                if(!frameValid||!Stateful||e.Delta==0)return;
                int d=Math.Max(-1200,Math.Min(1200,e.Delta));
                Point p=e.Location; Rectangle r=ImageRect(); if(!r.Contains(p))return;
                Enqueue(new InputCommand{Kind="wheel",X=ScaleX(p,r),Y=ScaleY(p,r),WheelDelta=d});
            };
            picture.MouseCaptureChanged+=(s,e)=>{if(!picture.Capture&&heldButtons.Count>0)ReleaseAllLocal();};
            Activated+=(s,e)=>SyncSystemKeys();
            Deactivate+=(s,e)=>{DetachSystemKeys();ReleaseAllLocal();};
            HandleDestroyed+=(s,e)=>DetachSystemKeys();
            zoomChoice.DropDown+=(s,e)=>{DetachSystemKeys();ReleaseAllLocal();};
            zoomChoice.DropDownClosed+=(s,e)=>SyncSystemKeys();

            KeyDown+=async (s,e)=>{
                if(!frameValid||Stateful)return;
                if(e.KeyCode==Keys.ControlKey||e.KeyCode==Keys.ShiftKey||e.KeyCode==Keys.Menu)return;
                if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Back||e.KeyCode==Keys.Tab||e.KeyCode==Keys.Escape||e.KeyCode==Keys.Delete)
                    await SendKey((int)e.KeyCode);
            };
            KeyPress+=async (s,e)=>{if(frameValid&&!Stateful&&!Char.IsControl(e.KeyChar)&&!Char.IsSurrogate(e.KeyChar))await SendText(e.KeyChar);};
            UiLocalization.Attach(this);
        }
        private async Task RunFeatureAction(Button button,Func<Func<Task>> action)
        {
            if(closingFinished||stop.IsCancellationRequested)return;
            button.Enabled=false;
            try {var callback=action();if(callback==null)throw new InvalidOperationException(UiLocalization.Text("이 연결에서는 사용할 수 없습니다."));await callback();}
            catch(OperationCanceledException){state.Text=UiLocalization.Text("작업을 취소했습니다.");}
            catch(Exception ex){if(!IsDisposed)MessageBox.Show(this,ex.Message,UiLocalization.Text("요청 실패"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            finally {if(!button.IsDisposed&&!stop.IsCancellationRequested)button.Enabled=true;}
        }
        // Compose on the local IME. Never forward intermediate jamo, the confirmation
        // key, or clipboard contents. Use the same authorized input queue as key taps.
        private void ComposeText(){
            if(!frameValid||!InputAllowed||inputFailed)return;
            long epoch=generation;
            ReleaseAllLocal();
            using(var dialog=new Form{Text=UiLocalization.Text("한글·문자 입력"),StartPosition=FormStartPosition.CenterParent,
                Font=Font,MinimizeBox=false,MaximizeBox=false,ClientSize=new Size(Math.Max(430,Font.Height*21),Math.Max(110,Font.Height*6)),FormBorderStyle=FormBorderStyle.FixedDialog}){
                var edit=new TextBox {MaxLength=16,ShortcutsEnabled=false,AllowDrop=false,ImeMode=ImeMode.On,ContextMenu=new ContextMenu()};
                var send=new SoftButton{Text=UiLocalization.Text("입력하기"),AutoSize=true,DialogResult=DialogResult.OK};
                var row=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(10),WrapContents=false};
                edit.Width=dialog.ClientSize.Width-32;row.Controls.Add(edit);row.Controls.Add(send);
                dialog.Controls.Add(row);dialog.AcceptButton=send;UiTheme.Apply(dialog,BackColor.GetBrightness()<0.5);
                if(dialog.ShowDialog(this)!=DialogResult.OK||!frameValid||inputFailed||epoch!=generation||stop.IsCancellationRequested)return;
                var commands=ComposedInput(edit.Text);edit.Clear();
                if(commands==null||pending.Count+commands.Length>MaxPendingSends){
                    MessageBox.Show(this,UiLocalization.Text("한 번에 일반 문자 1~16자를 입력하세요. 대기 중이면 잠시 후 다시 시도하세요."));return;
                }
                foreach(var command in commands)if(!Enqueue(command))break;
            }
        }
        internal static InputCommand[] ComposedInput(string value){
            if(string.IsNullOrEmpty(value)||value.Length>16)return null;
            var result=new InputCommand[value.Length];
            for(int i=0;i<value.Length;i++){
                if(char.IsControl(value[i])||char.IsSurrogate(value[i]))return null;
                result[i]=new InputCommand{Kind="text",Text=value[i].ToString()};
            }
            return result;
        }
        internal static int PhysicalKey(int vk,long flags){
            bool extended=(flags&0x1000000)!=0;
            if(vk==0x10)return ((flags>>16)&255)==0x36?0xA1:0xA0;
            if(vk==0x11)return extended?0xA3:0xA2;
            if(vk==0x12)return extended?0xA5:0xA4;
            return vk;
        }
        protected override bool ProcessKeyEventArgs(ref Message m){
            if(Stateful&&(m.Msg==0x101||m.Msg==0x105)){
                int key=PhysicalKey((int)m.WParam,m.LParam.ToInt64());
                if(heldKeys.Remove(key))Enqueue(new InputCommand{Kind="keyUp",KeyCode=key});
                return true;
            }
            return base.ProcessKeyEventArgs(ref m);
        }
        // Stateful: every VK down (Ctrl/Shift/Alt, Tab, arrows, ...) is consumed here so dialog navigation and KeyPress (WM_CHAR)
        // never duplicate it. Shell shortcuts have a separate foreground-only route.
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            const int WM_KEYDOWN=0x0100,WM_SYSKEYDOWN=0x0104;
            if(Stateful&&frameValid&&!inputFailed&&(msg.Msg==WM_KEYDOWN||msg.Msg==WM_SYSKEYDOWN)) {
                int vk=PhysicalKey((int)(keyData&Keys.KeyCode),msg.LParam.ToInt64());
                // Without an active shell-key route keep Win local, never fire it on both machines.
                if(vk==0x5B||vk==0x5C)return base.ProcessCmdKey(ref msg,keyData);
                if(vk==0xE5||vk==0xE7)return true; // IME process/packet are not physical keys
                if(vk>=1&&vk<=254&&!InputSafety.IsMouseVk(vk)) {
                    // Auto-repeat re-sends keyDown (target keeps a single held entry).
                    if(Enqueue(new InputCommand{Kind="keyDown",KeyCode=vk}))heldKeys.Add(vk);
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        private static int ButtonIndex(MouseButtons b) { return b==MouseButtons.Left?0:b==MouseButtons.Right?1:b==MouseButtons.Middle?2:-1; }
        // Clears local held state and asks the target to release (no automatic re-press later).
        private void ReleaseAllLocal()
        {
            bool had=heldKeys.Count+heldButtons.Count>0;
            heldKeys.Clear(); heldButtons.Clear();
            if(picture.Capture)picture.Capture=false;
            if(had&&Stateful&&frameValid&&!inputFailed) {
                // Preserve only the actual HTTP request in flight. Unsent downs must not run after focus loss.
                int keep=Math.Min(inFlightCount,pending.Count);
                if(pending.Count>keep)pending.RemoveRange(keep,pending.Count-keep);
                Enqueue(new InputCommand{Kind="releaseAll"});
            }
        }
        internal Task CloseSessionAsync()
        {
            if(closeTask==null)closeTask=CloseSessionCore();
            return closeTask;
        }
        private async Task CloseSessionCore()
        {
            DetachSystemKeys();pollTimer.Stop(); stop.Cancel();
            try { await client.RevokeAsync(sessionId,CancellationToken.None); } catch { }
        }
        private async void OnClosing(object sender,FormClosingEventArgs e)
        {
            if(!reconnectClosing){UserClosed=true;UserIntentCancellation.Cancel();}
            if(closingFinished)return;
            if(!diagCloseLogged){diagCloseLogged=true;DiagnosticLog.Event(DiagEvent.ViewerClose,diagCorrelation,DiagValue.Of(DiagKey.Close,reconnectClosing?DiagViewerClose.Reconnect:DiagViewerClose.User),
                DiagValue.Of(DiagKey.HadError,inputFailed),DiagValue.Of(DiagKey.Value,remoteEnded),DiagValue.Of(DiagKey.Count,(long)FrameCount));}
            e.Cancel=true;
            ReleaseAllLocal();
            await CloseSessionAsync();
            closingFinished=true;
            if(!closingCloseQueued&&!IsDisposed&&IsHandleCreated){closingCloseQueued=true;BeginInvoke(new Action(Close));}
        }
        private SecureSessionAdapter frameSource;
        private int framePosted;
        private bool framePending;
        private readonly VideoCodec decoder=new VideoCodec(false);
        private long decodedVideo;
        private bool videoFailed;
        private Bitmap DecodeDisplay(FramePacket f){
            if(!f.Video){decodedVideo=0;decoder.Reset();return DecodeFrame(f);}
            if(videoFailed)return null;
            if(f.VideoStart)decoder.Reset();
            else if(decodedVideo==0||decodedVideo+1!=f.Sequence)return null;
            var image=decoder.Decode(f.Jpeg,f.Width,f.Height);
            if(image!=null)decodedVideo=f.Sequence;
            return image;
        }
        // Coalesce UI wakeups; the secure adapter retains a bounded reference window for video.
        private void QueueFrame()
        {
            if(Interlocked.Exchange(ref framePosted,1)!=0)return;
            try { BeginInvoke(new Action(OnFrameAvailable)); }
            catch(InvalidOperationException){Interlocked.Exchange(ref framePosted,0);} // handle closing
        }
        private async void OnFrameAvailable()
        {
            Interlocked.Exchange(ref framePosted,0);
            if(IsDisposed||!pollTimer.Enabled||stop.IsCancellationRequested)return;
            if(polling){framePending=true;return;}
            await PollOnce();
        }
        private static Bitmap DecodeFrame(FramePacket f)
        {
            if(f.Lossless)return StillFrameEncoder.Decode(f);
            using(var ms=new System.IO.MemoryStream(f.Jpeg,false))
            using(var src=Image.FromStream(ms,false,true))
            {
                if(src.Width!=f.Width||src.Height!=f.Height)throw new InvalidOperationException("decoded JPEG size mismatch");
                return new Bitmap(src);
            }
        }
        private async Task PollOnce()
        {
            if(polling||remoteEnded||stop.IsCancellationRequested)return;polling=true;
            try {
                var networkWatch=System.Diagnostics.Stopwatch.StartNew();
                FramePacket f=await wire.GetFrameForDisplayAsync(sessionId,stop.Token,firstFrameReceived?generation:0,firstFrameReceived?lastSequence:0);
                double frameRtt=networkWatch.Elapsed.TotalMilliseconds;
                if(stop.IsCancellationRequested||IsDisposed)return;
                if(f==null){showingFps=false;ReleaseAllLocal();frameValid=false;state.Text=UiLocalization.Text("화면 공유가 중지되었습니다.");return;}
                if(f.IsDuplicate&&firstFrameReceived&&f.Generation==generation&&f.Sequence==lastSequence){displaySamples.Duplicates++;LogDisplayWindow();return;} // already shown; structure validated
                // Keep the old image and its input mapping together until decode completes.
                var decodeWatch=System.Diagnostics.Stopwatch.StartNew();
                if(f.MoreVideo)framePending=true;
                var next=await Task.Run(()=>DecodeDisplay(f),stop.Token);
                if(next==null){
                    framePending=false;ReleaseAllLocal();frameValid=false;
                    if(!videoFailed){videoFailed=true;decoder.Reset();wire.Secure.StopVideo();}
                    return;
                }
                if(stop.IsCancellationRequested||IsDisposed||remoteEnded){next.Dispose();return;}
                if(frameSource!=null&&!frameSource.Ready){next.Dispose();throw new InvalidOperationException("Secure session ended during decode.");}
                if(generation!=0&&generation!=f.Generation) {
                    frameValid=false; pending.Clear(); heldKeys.Clear(); heldButtons.Clear();
                    if(picture.Capture)picture.Capture=false;
                }
                generation=f.Generation;
                if(f.StatefulInputVersion!=statefulVersion) {
                    // Version change mid-stream: drop local holds (target guard releases on its own TTL/lease) and never
                    // send stateful kinds to a target that no longer advertises them.
                    heldKeys.Clear(); heldButtons.Clear(); if(picture.Capture)picture.Capture=false;
                    statefulVersion=f.StatefulInputVersion;
                }
                pollTimer.Interval=f.MediaOptimizationVersion==1?MediaWire.OptimizedFrameIntervalMs:100;
                var old=picture.Image;
                bool sizeChanged=old==null||old.Size!=next.Size;
                picture.Image=next;if(old!=null)old.Dispose();
                double decodeMs=decodeWatch.Elapsed.TotalMilliseconds;
                if(sizeChanged)ApplyViewerZoom();
                displaySamples.Record(f.Sequence,f.Jpeg.Length,f.Lossless,sizeChanged,decodeMs:(long)Math.Round(decodeMs));
                LogDisplayWindow();
                frameValid=!inputFailed&&!peerFailed&&InputAllowed;firstFrameReceived=true;lastSequence=f.Sequence;FrameCount++;
                if(FrameCount==1)FirstDisplay?.Invoke();
                if(FrameCount==1)DiagnosticLog.Event(DiagEvent.ViewerFirstFrame,diagCorrelation,DiagValue.Of(DiagKey.ElapsedMs,preparingWatch.ElapsedMilliseconds),DiagValue.Of(DiagKey.ResponseMs,(long)frameRtt),
                    DiagValue.Of(DiagKey.Stateful,f.StatefulInputVersion==1),DiagValue.Of(DiagKey.Optimized,f.MediaOptimizationVersion==1),DiagValue.Of(DiagKey.Direct,wire.Secure!=null&&wire.Secure.HasDirectScreen));
                long now=fpsClock.ElapsedMilliseconds;
                uniqueFrameTicks.Enqueue(now);
                while(uniqueFrameTicks.Count>0&&now-uniqueFrameTicks.Peek()>=FpsWindowMs)uniqueFrameTicks.Dequeue();
                if(!showingFps){showingFps=true;fpsStart=now;nextStats=now;RefreshFps();}
            } catch(OperationCanceledException) { }
              catch(MediaHttpException ex) when(ex.StatusCode==409&&ex.EndReason!=null) { FinishRemoteEnd(ex.EndReason); }
              catch(MediaHttpException ex) when(ex.StatusCode==409&&!firstFrameReceived)
              {
                  frameValid=false;
                  if(preparingWatch.ElapsedMilliseconds<PreparingGraceMs){state.Text=UiLocalization.Text("상대가 화면 공유를 준비하는 중입니다…");}
                  else{DiagPollFailure(ex,true);pollTimer.Stop();UiLocalization.BindFormat(state,"화면 공유가 시작되지 않았습니다 (승인/공유 필요): {0}",ex.Message);}
              }
              catch(Exception ex){showingFps=false;DiagPollFailure(ex,false);ReleaseAllLocal();frameValid=false;UiLocalization.BindFormat(state,"프레임 오류: {0}",ex.Message);
                  if(!networkReported&&!stop.IsCancellationRequested&&wire.Secure!=null&&MainForm.IsRecoverableNetworkFailure(wire.Secure.Failure)){networkReported=true;pollTimer.Stop();var notify=NetworkInterrupted;if(notify!=null)notify();}
              }
            finally {
                polling=false;if(stop.IsCancellationRequested)decoder.Dispose();
                if(!IsDisposed){ShowPeerFailure(PeerFailure);SyncSystemKeys();}
                if(framePending){framePending=false;if(!IsDisposed&&pollTimer.Enabled&&!stop.IsCancellationRequested)QueueFrame();}
            }
        }
        // Fixed typed reason received from the peer (never free text). A local first failure keeps priority and the received
        // reason is never re-notified to the peer; polling continues so a later remote end is still observed.
        private bool peerFailed;
        private PeerInputFailureReason PeerFailure { get { var s=wire.Secure; return s!=null?s.PeerInputFailure:PeerInputFailureReason.None; } }
        private void ShowPeerFailure(PeerInputFailureReason peer)
        {
            if(peer==PeerInputFailureReason.None||inputFailed||IsDisposed)return;
            if(!peerFailed) {
                peerFailed=true; frameValid=false; pending.Clear(); heldKeys.Clear(); heldButtons.Clear();
                try { if(picture.Capture)picture.Capture=false; } catch { }
            }
            EndReason="error-stopped";
            UiLocalization.Bind(state,PeerFailureText(peer));
        }
        private static string PeerFailureText(PeerInputFailureReason peer)
        {
            switch(peer) {
                case PeerInputFailureReason.QueueOverflow: return "상대 PC 입력 오류: 입력 대기열 초과로 연결이 중단되었습니다.";
                case PeerInputFailureReason.QueueAge: return "상대 PC 입력 오류: 입력 지연 750ms 초과로 연결이 중단되었습니다.";
                case PeerInputFailureReason.AuthorityExpired: return "상대 PC 입력 오류: 입력 권한 확인 시간이 초과되어 연결이 중단되었습니다.";
                case PeerInputFailureReason.ContextMismatch: return "상대 PC 입력 오류: 세션 상태가 바뀌어 연결이 중단되었습니다.";
                case PeerInputFailureReason.NativeFailure: return "상대 PC 입력 오류: 입력을 적용하지 못해 연결이 중단되었습니다.";
                case PeerInputFailureReason.InputSafetyFailure: return "상대 PC 입력 오류: 입력 안전 검사 실패로 연결이 중단되었습니다.";
                case PeerInputFailureReason.ProtocolFailure: return "상대 PC 입력 오류: 입력 프로토콜 오류로 연결이 중단되었습니다.";
                case PeerInputFailureReason.StatefulUnsupported: return "상대 PC 입력 오류: 상태 입력을 지원하지 않아 연결이 중단되었습니다.";
                case PeerInputFailureReason.SendFailed: return "상대 PC 입력 오류: 입력 전송 실패로 연결이 중단되었습니다.";
                default: return "상대 PC 입력 오류로 연결이 중단되었습니다.";
            }
        }
        // clamp=true (stateful release/drag while captured): coordinates outside the image are clamped onto its edge.
        private bool SendPointer(string kind,Point p,int button,bool clamp)
        {
            Rectangle r=ImageRect(); if(r.Width<=0||r.Height<=0)return false;
            if(kind=="move") {
                long now=queueClock.ElapsedMilliseconds; if(now-lastMoveTick<(Stateful?StatefulMoveThrottleMs:LegacyMoveThrottleMs))return false;
                if(!clamp&&!r.Contains(p))return false; lastMoveTick=now;
            } else if(!clamp&&!r.Contains(p))return false;
            if(clamp)p=new Point(Math.Max(r.Left,Math.Min(r.Right-1,p.X)),Math.Max(r.Top,Math.Min(r.Bottom-1,p.Y)));
            return Enqueue(new InputCommand{Kind=kind,X=ScaleX(p,r),Y=ScaleY(p,r),Button=button});
        }
        internal static int ScaleX(Point p,Rectangle r) { return (int)(((long)(p.X-r.Left)*65535+(r.Width-1)/2)/Math.Max(1,r.Width-1)); }
        internal static int ScaleY(Point p,Rectangle r) { return (int)(((long)(p.Y-r.Top)*65535+(r.Height-1)/2)/Math.Max(1,r.Height-1)); }
        private Task SendKey(int key) { Enqueue(new InputCommand{Kind="key",KeyCode=key}); return Task.CompletedTask; }
        private Task SendText(char ch) { Enqueue(new InputCommand{Kind="text",Text=ch.ToString()}); return Task.CompletedTask; }
        // UI thread only. Sequence is assigned at enqueue. Returns false when nothing was queued.
        private bool Enqueue(InputCommand c)
        {
            if(!frameValid||inputFailed||stop.IsCancellationRequested||IsDisposed)return false;
            if(MediaWire.IsStatefulKind(c.Kind)&&!Stateful)return false; // old target: never an accidental down
            // The head is in flight while pumping, so it is never mutated.
            if(c.Kind=="move"&&pending.Count>Math.Max(pumping?1:0,inFlightCount)&&pending[pending.Count-1].Command.Kind=="move") {
                var last=pending[pending.Count-1].Command; last.X=c.X; last.Y=c.Y; pending[pending.Count-1].EnqueuedMs=queueClock.ElapsedMilliseconds; return true; // consecutive moves only
            }
            if(pending.Count>=MaxPendingSends) { FailInput(UiLocalization.Format("입력 대기열 초과({0})",MaxPendingSends),DiagViewerInputFailure.QueueOverflow,null); return false; }
            c.Generation=generation; c.Sequence=++sequence;
            pending.Add(new PendingInput{Command=c,EnqueuedMs=queueClock.ElapsedMilliseconds});
            if(!pumping){
                if(inShellCallback){pumping=true;BeginInvoke(new Action(Pump));}
                else Pump();
            }
            return true;
        }
        private async void Pump()
        {
            pumping=true;
            try {
                while(pending.Count>0&&!inputFailed) {
                    var next=pending[0];
                    long now=queueClock.ElapsedMilliseconds;
                    while(sentInputTicks.Count>0&&now-sentInputTicks.Peek()>=1000)sentInputTicks.Dequeue();
                    if(next.Command.Kind=="move"&&sentInputTicks.Count>=25) {
                        // A queued edge carries its own coordinates; never hold that edge behind budgeted motion.
                        if(pending.Count>1) { pending.RemoveAt(0); continue; }
                        await Task.Delay(25);
                        continue;
                    }
                    if(queueClock.ElapsedMilliseconds-next.EnqueuedMs>MaxQueueAgeMs) { FailInput(UiLocalization.Text("입력 지연 750ms 초과"),DiagViewerInputFailure.QueueAge,null,queueClock.ElapsedMilliseconds-next.EnqueuedMs); return; }
                    if(!frameValid||stop.IsCancellationRequested||IsDisposed||next.Command.Generation!=generation) {
                        // Not silently dropped: stateful holds are cleared locally; the target releases on its own TTL.
                        pending.Clear(); heldKeys.Clear(); heldButtons.Clear(); return;
                    }
                    if(MediaWire.IsStatefulKind(next.Command.Kind)&&!Stateful) { FailInput(UiLocalization.Text("상대가 상태 입력을 더 이상 지원하지 않습니다"),DiagViewerInputFailure.StatefulUnsupported,null); return; }
                    var secure=wire.Secure;
                    if(secure!=null&&secure.InputBatchingReady) { if(await PumpBatch(secure,next))continue; return; }
                    // Secure old-peer fallback: the original EnqueuedMs is re-checked after the shared gate immediately before Seal.
                    long enqueued=next.EnqueuedMs; bool aged=false;
                    Action preSeal=()=>{ if(queueClock.ElapsedMilliseconds-enqueued>MaxQueueAgeMs){aged=true;throw new TimeoutException("input queue age");} };
                    try { inFlightCount=1; sentInputTicks.Enqueue(queueClock.ElapsedMilliseconds);
                        if(secure!=null)await secure.SendInputGuardedAsync(next.Command,stop.Token,preSeal); else await wire.SendInputAsync(sessionId,next.Command,stop.Token); }
                    catch(TimeoutException) when(aged) { FailInput(UiLocalization.Text("입력 지연 750ms 초과"),DiagViewerInputFailure.QueueAge,null,queueClock.ElapsedMilliseconds-enqueued); return; }
                    catch(OperationCanceledException) { pending.Clear(); return; }
                    catch(ObjectDisposedException) { pending.Clear(); return; }
                    catch(Exception ex) { if(remoteEnded||await TryObserveRemoteEnd(ex))return; FailInput(UiLocalization.Format("입력 전송 실패: {0}",ex.Message),DiagViewerInputFailure.SendFailed,ex); return; }
                    finally { inFlightCount=0; }
                    if(pending.Count>0&&pending[0]==next)pending.RemoveAt(0);
                }
            } finally { pumping=false; }
        }
        // One negotiated batch: the contiguous queue prefix of original event objects in order (never waits to fill).
        // Returns true to keep pumping. The oldest original EnqueuedMs is checked before the gate and again by the
        // pre-Seal guard after the gate; packing never resets a timestamp. Removes exactly the sent prefix afterwards.
        private async Task<bool> PumpBatch(SecureSessionAdapter secure,PendingInput head)
        {
            int n=1; long oldest=head.EnqueuedMs;
            while(n<pending.Count&&n<SecureSessionAdapter.MaxInputBatchEvents) {
                var p=pending[n];
                if(p.Command.Generation!=generation||(MediaWire.IsStatefulKind(p.Command.Kind)&&!Stateful))break; // left for the single-path checks
                if(p.EnqueuedMs<oldest)oldest=p.EnqueuedMs;
                n++;
            }
            if(queueClock.ElapsedMilliseconds-oldest>MaxQueueAgeMs) { FailInput(UiLocalization.Text("입력 지연 750ms 초과"),DiagViewerInputFailure.QueueAge,null,queueClock.ElapsedMilliseconds-oldest); return false; }
            var group=pending.GetRange(0,n); var commands=new System.Collections.Generic.List<InputCommand>(n);
            for(int i=0;i<n;i++)commands.Add(group[i].Command);
            bool aged=false; long sealAge=-1;
            Action preSeal=()=>{ sealAge=queueClock.ElapsedMilliseconds-oldest; if(sealAge>MaxQueueAgeMs){aged=true;throw new TimeoutException("input queue age");} };
            try { inFlightCount=n; sentInputTicks.Enqueue(queueClock.ElapsedMilliseconds); await secure.SendInputsAgedAsync(commands,stop.Token,preSeal,()=>sealAge); }
            catch(TimeoutException) when(aged) { FailInput(UiLocalization.Text("입력 지연 750ms 초과"),DiagViewerInputFailure.QueueAge,null,sealAge); return false; }
            catch(OperationCanceledException) { pending.Clear(); return false; }
            catch(ObjectDisposedException) { pending.Clear(); return false; }
            catch(Exception ex) { if(remoteEnded||await TryObserveRemoteEnd(ex))return false; FailInput(UiLocalization.Format("입력 전송 실패: {0}",ex.Message),DiagViewerInputFailure.SendFailed,ex); return false; }
            finally { inFlightCount=0; }
            if(pending.Count<n)return true;
            for(int i=0;i<n;i++)if(pending[i]!=group[i])return true;
            pending.RemoveRange(0,n);
            return true;
        }
        private async Task<bool> TryObserveRemoteEnd(Exception failure)
        {
            var invalid=failure as InvalidOperationException;
            if(invalid==null||ControlPlaneClient.HttpStatus(invalid)!=409)return false;
            // An input POST 409 alone may be a stale generation, not normal termination.
            // Confirm against a fresh authenticated frame response; never soften TLS/authorization errors.
            try { await wire.GetFrameAsync(sessionId,stop.Token); }
            catch(MediaHttpException end) when(end.StatusCode==409&&end.EndReason!=null) { FinishRemoteEnd(end.EndReason); return true; }
            catch { }
            return remoteEnded;
        }
        private void FinishRemoteEnd(string reason)
        {
            if(remoteEnded)return;
            var peer=PeerFailure; // read before the normal reason mapping: a fixed peer failure is never shown as a normal end
            bool priorInputFailure=inputFailed;
            DetachSystemKeys();remoteEnded=true; EndReason=priorInputFailure||peer!=PeerInputFailureReason.None?"error-stopped":reason; frameValid=false;
            DiagnosticLog.Event(DiagEvent.ViewerClose,diagCorrelation,DiagValue.Of(DiagKey.Close,DiagViewerClose.RemoteEnd),DiagValue.Of(DiagKey.EndReason,DiagnosticLog.NormalizeEndReason(reason)),
                DiagValue.Of(DiagKey.HadError,priorInputFailure),DiagValue.Of(DiagKey.Count,(long)FrameCount));
            pending.Clear(); heldKeys.Clear(); heldButtons.Clear();
            if(picture.Capture)picture.Capture=false;
            pollTimer.Stop(); heartbeatTimer.Stop(); stop.Cancel();
            if(priorInputFailure)return; // a later revoke acknowledgment must not hide our earlier real input failure
            if(peer!=PeerInputFailureReason.None) { ShowPeerFailure(peer); return; }
            state.Text=UiLocalization.Text(reason=="user-stopped"?"상대방이 화면 공유를 끝냈습니다.":
                reason=="session-ended"?"연결이 종료되었습니다.":
                reason=="expired"?"원격 연결이 만료되어 종료되었습니다.":
                "상대 PC의 화면 공유가 오류로 중단되었습니다.");
        }
        // Fail closed: clear queue and local holds, stop input, and revoke the session (target releases on lease loss).
        // reason is already localized; ageMs is the original queue age (numeric only) for QueueAge, otherwise -1.
        private void FailInput(string reason,DiagViewerInputFailure kind,Exception error,long ageMs=-1)
        {
            if(inputFailed)return; inputFailed=true; frameValid=false;DetachSystemKeys();
            if(error==null)DiagnosticLog.Event(DiagEvent.ViewerInputFailure,diagCorrelation,DiagValue.Of(DiagKey.Reason,kind),DiagValue.Of(DiagKey.Count,(long)pending.Count),DiagValue.Of(DiagKey.AgeMs,ageMs));
            else DiagnosticLog.Failure(DiagEvent.ViewerInputFailure,diagCorrelation,error,DiagValue.Of(DiagKey.Reason,kind),DiagValue.Of(DiagKey.Count,(long)pending.Count),DiagValue.Of(DiagKey.AgeMs,ageMs));
            pending.Clear(); heldKeys.Clear(); heldButtons.Clear();
            try { if(picture.Capture)picture.Capture=false; } catch { }
            if(!IsDisposed)UiLocalization.BindFormat(state,"{0} — 입력을 중지하고 세션을 종료합니다.",reason);
            var ignored=NotifyInputFailureThenCloseAsync(kind);
        }
        // Local failure is already recorded and released above; the typed notice is bounded (250ms) before the existing revoke.
        private async Task NotifyInputFailureThenCloseAsync(DiagViewerInputFailure kind)
        {
            var secure=wire.Secure;
            if(secure!=null) {
                var reason=kind==DiagViewerInputFailure.QueueOverflow?PeerInputFailureReason.QueueOverflow:kind==DiagViewerInputFailure.QueueAge?PeerInputFailureReason.QueueAge:
                    kind==DiagViewerInputFailure.StatefulUnsupported?PeerInputFailureReason.StatefulUnsupported:PeerInputFailureReason.SendFailed;
                try { await secure.NotifyInputFailureAsync(reason,250); } catch { }
            }
            await CloseSessionAsync();
        }
        private void ApplyViewerZoom()
        {
            if(zoomChoice.SelectedIndex<=0){imageViewport.AutoScroll=false;imageViewport.AutoScrollMinSize=Size.Empty;picture.Dock=DockStyle.Fill;picture.SizeMode=PictureBoxSizeMode.Zoom;return;}
            picture.Dock=DockStyle.None;picture.SizeMode=PictureBoxSizeMode.Zoom;imageViewport.AutoScroll=true;
            if(picture.Image==null)return;
            double scale=zoomChoice.SelectedIndex==1?1:zoomChoice.SelectedIndex==2?1.25:zoomChoice.SelectedIndex==3?1.5:2;
            var size=new Size((int)(picture.Image.Width*scale),(int)(picture.Image.Height*scale));
            if(picture.Size!=size){picture.Size=size;imageViewport.AutoScrollMinSize=size;}
        }
        private Rectangle ImageRect()
        {
            if(picture.Image==null)return Rectangle.Empty;
            float ratio=Math.Min((float)picture.ClientSize.Width/picture.Image.Width,(float)picture.ClientSize.Height/picture.Image.Height);
            int w=(int)(picture.Image.Width*ratio),h=(int)(picture.Image.Height*ratio);
            return new Rectangle((picture.ClientSize.Width-w)/2,(picture.ClientSize.Height-h)/2,w,h);
        }
    }
}
