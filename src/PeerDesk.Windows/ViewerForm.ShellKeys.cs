using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PeerDesk.Windows {
    internal sealed partial class ViewerForm {
        // Only the foreground, authorized viewer needs shell shortcuts that Windows
        // would otherwise consume before WinForms. Never inspect text or inject locally.
        delegate IntPtr ShellFilter(int code,IntPtr message,IntPtr data);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr SetWindowsHookEx(int type,ShellFilter filter,IntPtr module,uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string module);
        IntPtr shellHook;
        ShellFilter shellFilter;
        bool inShellCallback,hookUnavailable;
        bool CanRouteShell {
            get {
                return !IsDisposed&&!Disposing&&IsHandleCreated&&Enabled&&Visible&&WindowState!=FormWindowState.Minimized
                    &&GetForegroundWindow()==Handle&&ContainsFocus&&!zoomChoice.DroppedDown
                    &&Stateful&&frameValid&&InputAllowed&&!inputFailed&&!peerFailed&&!remoteEnded
                    &&!stop.IsCancellationRequested&&(wire.Secure==null||wire.Secure.Ready);
            }
        }
        void SyncSystemKeys(){
            if(!CanRouteShell){DetachSystemKeys();return;}
            if(shellHook!=IntPtr.Zero||hookUnavailable)return;
            if(shellFilter==null)shellFilter=FilterShell;
            shellHook=SetWindowsHookEx(13,shellFilter,GetModuleHandle(null),0);
            hookUnavailable=shellHook==IntPtr.Zero;
        }
        void DetachSystemKeys(){
            if(shellHook!=IntPtr.Zero){UnhookWindowsHookEx(shellHook);shellHook=IntPtr.Zero;}
            hookUnavailable=false;
        }
        internal static bool ShellShortcut(int key,bool alt,bool ctrl,bool repeatOrRelease){
            return key==0x5B||key==0x5C||(key==0x09&&(alt||repeatOrRelease))
                ||(key==0x1B&&(alt||ctrl||repeatOrRelease));
        }
        IntPtr FilterShell(int code,IntPtr message,IntPtr data){
            try{
                if(code==0&&shellHook!=IntPtr.Zero&&CanRouteShell){
                    int key=Marshal.ReadInt32(data);
                    if(key==0x5B||key==0x5C||key==0x09||key==0x1B){
                        int flags=Marshal.ReadInt32(data,8);
                        bool up=(flags&0x80)!=0,held=heldKeys.Contains(key);
                        bool ctrl=heldKeys.Contains(0xA2)||heldKeys.Contains(0xA3);
                        if((flags&0x12)==0&&(!up||held)&&ShellShortcut(key,(flags&0x20)!=0,ctrl,held&&up)){
                            inShellCallback=true;
                            if(up){
                                heldKeys.Remove(key);
                                Enqueue(new InputCommand{Kind="keyUp",KeyCode=key});
                            }else if(!held||key==0x09){
                                if(Enqueue(new InputCommand{Kind="keyDown",KeyCode=key}))heldKeys.Add(key);
                            }
                            return new IntPtr(1);
                        }
                    }
                }
            }catch(InvalidOperationException){ /* window is closing; let Windows handle the key */ }
            finally{inShellCallback=false;}
            return CallNextHookEx(IntPtr.Zero,code,message,data);
        }
    }
}
