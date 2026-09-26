# User-perspective QA input driver for a specific Unity Editor process.
# Coordinates are relative to the Unity main window's top-left (same as pixels in 'shot' images).
param(
    [Parameter(Mandatory=$true)][int]$UnityPid,
    [Parameter(Mandatory=$true)][ValidateSet('shot','click','dclick','rclick','mclick','drag','wheel','key','move','focus','fly','rect')][string]$Action,
    [int]$X=0,[int]$Y=0,[int]$X2=0,[int]$Y2=0,
    [ValidateSet('L','M','R')][string]$Button='L',
    [string]$Mods='',
    [string]$Key='',
    [int]$Delta=120,
    [int]$Steps=8,
    [int]$HoldMs=500,
    [string]$Out=''
)
$ErrorActionPreference='Stop'
if(-not ('QaInput2.Native' -as [type])){
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Threading;
namespace QaInput2{
public static class Native{
    [StructLayout(LayoutKind.Sequential)] public struct RECT{public int L,T,R,B;}
    [StructLayout(LayoutKind.Sequential)] struct MI{public int dx,dy;public uint data,flags,time;public UIntPtr extra;}
    [StructLayout(LayoutKind.Sequential)] struct KI{public ushort vk,scan;public uint flags,time;public UIntPtr extra;}
    [StructLayout(LayoutKind.Explicit)] struct U{[FieldOffset(0)]public MI m;[FieldOffset(0)]public KI k;}
    [StructLayout(LayoutKind.Sequential)] struct IN{public uint type;public U u;}
    [DllImport("user32.dll")] static extern uint SendInput(uint n,IN[] i,int size);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code,uint mapType);
    [StructLayout(LayoutKind.Sequential)] public struct POINT{public int X,Y;}
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int c);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a,uint b,bool f);
    static void Send(IN x){SendInput(1,new[]{x},Marshal.SizeOf(typeof(IN)));}
    public static void Mouse(uint flags,uint data){IN x=new IN();x.type=0;x.u.m.flags=flags;x.u.m.data=data;Send(x);}
    public static void Key(ushort vk,bool up){IN x=new IN();x.type=1;x.u.k.vk=vk;x.u.k.flags=up?2u:0u;
        // The Unity Input System identifies keys by the raw-input scan code; a virtual key alone (scan=0) is ignored.
        x.u.k.scan=(ushort)MapVirtualKey(vk,0);
        if(vk==0x25||vk==0x26||vk==0x27||vk==0x28||vk==0x2E||vk==0x24||vk==0x23||vk==0x21||vk==0x22){x.u.k.flags|=1u;}
        Send(x);}
    // SetCursorPos alone produces no raw-input delta (Mouse.delta stays zero), so send the relative motion first
    // and then snap to the exact target to cancel pointer acceleration.
    public static void MoveTo(int sx,int sy){
        POINT p;
        if(GetCursorPos(out p)&&(p.X!=sx||p.Y!=sy)){IN x=new IN();x.type=0;x.u.m.dx=sx-p.X;x.u.m.dy=sy-p.Y;x.u.m.flags=1u;Send(x);}
        SetCursorPos(sx,sy);
    }
    public static void Activate(IntPtr h){
        if(IsIconic(h)){ShowWindow(h,9);}
        if(GetForegroundWindow()==h){return;}
        uint ig;IntPtr fg=GetForegroundWindow();uint ft=GetWindowThreadProcessId(fg,out ig);uint ct=GetCurrentThreadId();
        bool at=ft!=0&&ft!=ct&&AttachThreadInput(ct,ft,true);
        try{BringWindowToTop(h);SetForegroundWindow(h);}finally{if(at){AttachThreadInput(ct,ft,false);}}
        System.Threading.Thread.Sleep(150);
    }
}}
'@
}
[void][QaInput2.Native]::SetProcessDPIAware()
$proc=Get-Process -Id $UnityPid
$h=$proc.MainWindowHandle
if($h -eq [IntPtr]::Zero){throw "Unity main window not found"}
$r=New-Object QaInput2.Native+RECT
[void][QaInput2.Native]::GetWindowRect($h,[ref]$r)
$L=$r.L;$T=$r.T
function VK([string]$name){
    switch($name.ToLowerInvariant()){
        'alt'{0x12}'ctrl'{0x11}'shift'{0x10}'esc'{0x1B}'escape'{0x1B}'enter'{0x0D}'tab'{0x09}'space'{0x20}
        'delete'{0x2E}'del'{0x2E}'backspace'{0x08}'up'{0x26}'down'{0x28}'left'{0x25}'right'{0x27}
        'home'{0x24}'end'{0x23}'pageup'{0x21}'pagedown'{0x22}
        # Single chars '-' and '.' map to VK_INSERT/VK_DELETE via [char]; use these names instead.
        'minus'{0xBD}'period'{0xBE}
        'f1'{0x70}'f2'{0x71}'f3'{0x72}'f4'{0x73}'f5'{0x74}'f6'{0x75}'f7'{0x76}'f8'{0x77}'f9'{0x78}'f10'{0x79}'f11'{0x7A}'f12'{0x7B}
        default{
            if($name.Length -eq 1){[int][char]$name.ToUpperInvariant()}else{throw "unknown key $name"}
        }
    }
}
$modKeys=@()
if($Mods){$modKeys=$Mods.Split(',')|Where-Object{$_}|ForEach-Object{VK $_}}
function ModsDown{foreach($m in $modKeys){[QaInput2.Native]::Key([uint16]$m,$false);Start-Sleep -Milliseconds 30}}
function ModsUp{foreach($m in $modKeys){[QaInput2.Native]::Key([uint16]$m,$true);Start-Sleep -Milliseconds 30}}
$down=@{L=0x0002;M=0x0020;R=0x0008};$up=@{L=0x0004;M=0x0040;R=0x0010}
function Shot([string]$path){
    Add-Type -AssemblyName System.Drawing
    $w=$r.R-$r.L;$hh=$r.B-$r.T
    $bmp=New-Object System.Drawing.Bitmap($w,$hh)
    $g=[System.Drawing.Graphics]::FromImage($bmp)
    try{$g.CopyFromScreen($r.L,$r.T,0,0,$bmp.Size)}finally{$g.Dispose()}
    if($script:X2 -gt 0 -and $script:Y2 -gt 0){
        # crop region X,Y..X2,Y2 and keep native pixels
        $crop=New-Object System.Drawing.Rectangle($script:X,$script:Y,($script:X2-$script:X),($script:Y2-$script:Y))
        $c=$bmp.Clone($crop,$bmp.PixelFormat);$bmp.Dispose();$bmp=$c
    }
    $bmp.Save($path,[System.Drawing.Imaging.ImageFormat]::Png);$bmp.Dispose()
    "shot $path rect=($($r.L),$($r.T),$($r.R),$($r.B))"
}
if($Action -eq 'rect'){"rect=($($r.L),$($r.T),$($r.R),$($r.B))";return}
[QaInput2.Native]::Activate($h)
switch($Action){
    'focus'{"focused fg=$([QaInput2.Native]::GetForegroundWindow()) target=$h"}
    'shot'{
        if(-not $Out){$Out=Join-Path $PSScriptRoot ("shot-"+(Get-Date -Format 'HHmmss')+".png")}
        Start-Sleep -Milliseconds 250
        Shot $Out
    }
    'move'{[QaInput2.Native]::MoveTo($L+$X,$T+$Y);"moved"}
    {$_ -in 'click','dclick','rclick','mclick'}{
        $b=switch($Action){'rclick'{'R'}'mclick'{'M'}default{$Button}}
        [QaInput2.Native]::MoveTo($L+$X,$T+$Y);Start-Sleep -Milliseconds 60
        ModsDown
        $n=if($Action -eq 'dclick'){2}else{1}
        for($i=0;$i -lt $n;$i++){
            [QaInput2.Native]::Mouse([uint32]$down[$b],0);Start-Sleep -Milliseconds 40
            [QaInput2.Native]::Mouse([uint32]$up[$b],0);Start-Sleep -Milliseconds 70
        }
        ModsUp
        "$Action $b at ($X,$Y) mods=$Mods"
    }
    'drag'{
        [QaInput2.Native]::MoveTo($L+$X,$T+$Y);Start-Sleep -Milliseconds 80
        ModsDown
        [QaInput2.Native]::Mouse([uint32]$down[$Button],0);Start-Sleep -Milliseconds 80
        for($i=1;$i -le $Steps;$i++){
            $px=[int]($X+($X2-$X)*$i/$Steps);$py=[int]($Y+($Y2-$Y)*$i/$Steps)
            [QaInput2.Native]::MoveTo($L+$px,$T+$py);Start-Sleep -Milliseconds 40
        }
        Start-Sleep -Milliseconds 80
        [QaInput2.Native]::Mouse([uint32]$up[$Button],0);Start-Sleep -Milliseconds 40
        ModsUp
        "drag $Button ($X,$Y)->($X2,$Y2) mods=$Mods"
    }
    'wheel'{
        [QaInput2.Native]::MoveTo($L+$X,$T+$Y);Start-Sleep -Milliseconds 60
        ModsDown
        $count=[Math]::Max(1,$Steps)
        if($PSBoundParameters.ContainsKey('Steps') -eq $false){$count=1}
        $wheelData=[BitConverter]::ToUInt32([BitConverter]::GetBytes([int32]$Delta),0)
        for($i=0;$i -lt $count;$i++){[QaInput2.Native]::Mouse(0x0800,$wheelData);Start-Sleep -Milliseconds 60}
        ModsUp
        "wheel $Delta x$count at ($X,$Y)"
    }
    'key'{
        if($X -gt 0 -or $Y -gt 0){[QaInput2.Native]::MoveTo($L+$X,$T+$Y);Start-Sleep -Milliseconds 60}
        ModsDown
        $vk=VK $Key
        [QaInput2.Native]::Key([uint16]$vk,$false);Start-Sleep -Milliseconds ([Math]::Max(30,$HoldMs))
        [QaInput2.Native]::Key([uint16]$vk,$true);Start-Sleep -Milliseconds 40
        ModsUp
        "key $Key hold=$HoldMs mods=$Mods"
    }
    'fly'{
        # RMB held at (X,Y), hold keys in -Key (comma separated) for HoldMs, optional mouse move to X2,Y2
        [QaInput2.Native]::MoveTo($L+$X,$T+$Y);Start-Sleep -Milliseconds 80
        [QaInput2.Native]::Mouse(0x0008,0);Start-Sleep -Milliseconds 120
        $keys=$Key.Split(',')|Where-Object{$_}|ForEach-Object{VK $_}
        foreach($k in $keys){[QaInput2.Native]::Key([uint16]$k,$false)}
        $t0=Get-Date
        $i=0
        while(((Get-Date)-$t0).TotalMilliseconds -lt $HoldMs){
            if($X2 -ne 0 -or $Y2 -ne 0){
                $i++;$f=[Math]::Min(1.0,((Get-Date)-$t0).TotalMilliseconds/$HoldMs)
                [QaInput2.Native]::MoveTo($L+[int]($X+($X2-$X)*$f),$T+[int]($Y+($Y2-$Y)*$f))
            }
            Start-Sleep -Milliseconds 30
        }
        foreach($k in $keys){[QaInput2.Native]::Key([uint16]$k,$true)}
        Start-Sleep -Milliseconds 60
        [QaInput2.Native]::Mouse(0x0010,0);Start-Sleep -Milliseconds 60
        "fly keys=$Key hold=$HoldMs"
    }
}
