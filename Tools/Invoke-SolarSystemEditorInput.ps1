# Real OS-input acceptance for the SolarSystem demo in the open Editor (Play mode).
# Sends keyboard (SendInput with scan codes) and mouse input (Tools/Invoke-OmniUserQaInput.ps1) to the Game View and compares
# the Director state (Tools/Invoke-SolarSystem.ps1 status) before and after each step. Internal APIs are not used for the
# operations themselves. Writes TestResults/SolarSystem/EditorInput/<RunId>/result.json and window screenshots.
# The Game View must be visible; coordinates are derived from 'gameview-rect' (physical pixels) and the Unity window rect.
param(
    [Parameter(Mandatory=$true)][int]$UnityPid,
    [string]$RunId=(Get-Date -Format 'yyyyMMdd-HHmmss'),
    # Centre of the HUD 'Mars' button in Unity-window pixels. The button rows wrap with the Game View width,
    # so read it from 00-start.png. 0 skips the button step.
    [int]$MarsButtonX=0,
    [int]$MarsButtonY=0
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$qa=Join-Path $PSScriptRoot 'Invoke-OmniUserQaInput.ps1'
$bridge=Join-Path $PSScriptRoot 'Invoke-SolarSystem.ps1'
$out=Join-Path $root "TestResults/SolarSystem/EditorInput/$RunId"
New-Item -ItemType Directory -Force -Path $out | Out-Null

function Status(){
    $text=(& $bridge -Command status -TimeoutSeconds 60) -join "`n"
    $map=@{}
    foreach($line in $text -split "`n"){
        if($line -match '^(\w+)=(.*)$'){$map[$Matches[1]]=$Matches[2].Trim()}
    }
    $map['raw']=$text
    return $map
}
function Field($status,$name,$pattern){
    if($status['raw'] -match $pattern){return $Matches[1]}
    return $null
}

$window=& $qa -UnityPid $UnityPid -Action rect
if($window -notmatch 'rect=\((-?\d+),(-?\d+),(-?\d+),(-?\d+)\)'){throw "Unity window rect not found: $window"}
$winLeft=[int]$Matches[1];$winTop=[int]$Matches[2]
$game=(& $bridge -Command gameview-rect -TimeoutSeconds 60) -join "`n"
if($game -notmatch 'x=(\d+) y=(\d+) width=(\d+) height=(\d+)'){throw "Game View rect not found: $game"}
$gx=[int]$Matches[1];$gy=[int]$Matches[2];$gw=[int]$Matches[3];$gh=[int]$Matches[4]
# Input point: upper-middle of the Game View, away from the bottom HUD buttons and the top-right text (Unity-window pixels).
# EditorWindow.position is in screen pixels (including the Game View toolbar); subtract the window origin.
$px=$gx+[int]($gw*0.35)-$winLeft
$py=$gy+[int]($gh*0.45)-$winTop


# Keyboard input reaches the Game View only when its child HWND owns the OS keyboard focus
# (Input System default: keyboards respect Game View focus). Activating the main window is not enough,
# so focus the child window under the input point, as Tools/Invoke-OmniGalaxyExternalInput.ps1 does.
if(-not ('SolarSystemInput.Focus' -as [type])){
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace SolarSystemInput{
public static class Focus{
    [StructLayout(LayoutKind.Sequential)] public struct POINT{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct KI{public ushort vk,scan;public uint flags,time;public UIntPtr extra;}
    [StructLayout(LayoutKind.Sequential)] struct MI{public int dx,dy;public uint data,flags,time;public UIntPtr extra;}
    [StructLayout(LayoutKind.Explicit)] struct U{[FieldOffset(0)]public MI m;[FieldOffset(0)]public KI k;}
    [StructLayout(LayoutKind.Sequential)] struct IN{public uint type;public U u;}
    [DllImport("user32.dll")] static extern uint SendInput(uint n,IN[] i,int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code,uint mapType);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetFocus();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a,uint b,bool f);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    public static bool At(int x,int y){
        SetProcessDPIAware();
        IntPtr target=WindowFromPoint(new POINT{X=x,Y=y});
        if(target==IntPtr.Zero){return false;}
        uint pid;uint targetThread=GetWindowThreadProcessId(target,out pid);uint current=GetCurrentThreadId();
        bool attached=AttachThreadInput(current,targetThread,true);
        try{
            for(int i=0;i<3;i++){SetFocus(target);System.Threading.Thread.Sleep(50);if(GetFocus()==target){return true;}}
            return false;
        }finally{if(attached){AttachThreadInput(current,targetThread,false);}}
    }
    // Relative mouse motion (MOUSEEVENTF_MOVE). SetCursorPos alone produces no raw-input delta, so Mouse.delta stays zero.
    public static void Move(int dx,int dy){IN m=new IN();m.type=0;m.u.m.dx=dx;m.u.m.dy=dy;m.u.m.flags=1;SendInput(1,new[]{m},Marshal.SizeOf(typeof(IN)));}
    public static void Button(uint flags){IN m=new IN();m.type=0;m.u.m.flags=flags;SendInput(1,new[]{m},Marshal.SizeOf(typeof(IN)));}
    public static void RightDrag(int dx,int steps){
        Button(0x0008);System.Threading.Thread.Sleep(120);
        for(int i=0;i<steps;i++){Move(dx/steps,0);System.Threading.Thread.Sleep(40);}
        System.Threading.Thread.Sleep(120);Button(0x0010);System.Threading.Thread.Sleep(60);
    }
    // The Input System identifies keys by the raw-input scan code, so a virtual key alone (scan=0) is ignored.
    public static void Key(ushort vk,int holdMs){
        ushort scan=(ushort)MapVirtualKey(vk,0);
        IN d=new IN();d.type=1;d.u.k.vk=vk;d.u.k.scan=scan;
        IN u=new IN();u.type=1;u.u.k.vk=vk;u.u.k.scan=scan;u.u.k.flags=2;
        SendInput(1,new[]{d},Marshal.SizeOf(typeof(IN)));System.Threading.Thread.Sleep(holdMs);
        SendInput(1,new[]{u},Marshal.SizeOf(typeof(IN)));System.Threading.Thread.Sleep(40);
    }
}}
'@
}
$editor=Join-Path $PSScriptRoot 'Invoke-OmniOpenEditorCommand.ps1'
function FocusGame(){
    # Editor focus (EditorWindow.Focus on the single Game View) and OS keyboard focus on its child window.
    $focus=(& $editor -Command focus-verification-game-view -TimeoutSeconds 60) -join "`n"
    if($focus -notmatch 'focused=True'){throw "Game View did not receive Editor focus: $focus"}
    & $qa -UnityPid $UnityPid -Action move -X $px -Y $py | Out-Null
    if(-not [SolarSystemInput.Focus]::At($winLeft+$px,$winTop+$py)){throw "The Game View child window did not receive OS focus at ($px,$py)"}
    Start-Sleep -Milliseconds 150
}
function Press([int]$vk,[int]$holdMs){FocusGame;[SolarSystemInput.Focus]::Key([uint16]$vk,$holdMs)}

$steps=[System.Collections.Generic.List[object]]::new()
function Record($name,$before,$after,$passed,$detail){
    $steps.Add([ordered]@{step=$name;passed=$passed;detail=$detail;before=$before['raw'];after=$after['raw']})
    "$name : $(if($passed){'PASS'}else{'FAIL'}) $detail"
}

& $bridge -Command timescale:86400 -TimeoutSeconds 60 | Out-Null
& $qa -UnityPid $UnityPid -Action click -X $px -Y $py | Out-Null
Start-Sleep -Milliseconds 400
$s0=Status
if((Field $s0 'pointer' 'pointerOverUi=(\w+)') -ne 'False'){throw "Input point is covered by the HUD: ($px,$py)"}
& $qa -UnityPid $UnityPid -Action shot -Out (Join-Path $out '00-start.png') | Out-Null

# 1. Digit 3 jumps to Earth and follows it after arrival.
Press 0x33 120
Start-Sleep -Seconds 4
$s1=Status
$ok=((Field $s1 'm' 'CameraMode=(\w+)') -eq 'Follow') -and ((Field $s1 't' 'target=(\w+)') -eq 'Earth')
Record 'key-3-jump-earth' $s0 $s1 $ok "mode=$(Field $s1 'm' 'CameraMode=(\w+)') target=$(Field $s1 't' 'target=(\w+)')"

# 2. Holding W for 0.6 s moves towards Earth (altitude decreases while following).
& $bridge -Command timescale:0 -TimeoutSeconds 60 | Out-Null
$a1=[double](Field $s1 'a' 'altitude=([0-9.eE+-]+)')
Press 0x57 600
Start-Sleep -Milliseconds 500
$s2=Status
$a2=[double](Field $s2 'a' 'altitude=([0-9.eE+-]+)')
Record 'key-W-forward' $s1 $s2 ($a2 -lt $a1*0.98) "altitude $a1 -> $a2"

# 3. One wheel notch up multiplies the speed factor by 1.65.
$f2=[double](Field $s2 'f' 'speedFactor=([0-9.eE+-]+)')
& $qa -UnityPid $UnityPid -Action wheel -X $px -Y $py -Delta 120 | Out-Null
Start-Sleep -Milliseconds 500
$s3=Status
$f3=[double](Field $s3 'f' 'speedFactor=([0-9.eE+-]+)')
Record 'wheel-up-speed' $s2 $s3 ([Math]::Abs($f3/$f2-1.65) -lt 1e-6) "speedFactor $f2 -> $f3"

# 4. A 120 px right-drag changes the orientation but not the Logical position.
$r3=Field $s3 'r' 'CameraRotation=(\(.*\))'
$p3=Field $s3 'p' 'CameraLogical=(.*)'
FocusGame
[SolarSystemInput.Focus]::RightDrag(120,12)
& $qa -UnityPid $UnityPid -Action drag -Button R -X $px -Y $py -X2 ($px+120) -Y2 $py -Steps 12 | Out-Null
Start-Sleep -Milliseconds 500
$s4=Status
$r4=Field $s4 'r' 'CameraRotation=(\(.*\))'
$p4=Field $s4 'p' 'CameraLogical=(.*)'
Record 'right-drag-look' $s3 $s4 (($r4 -ne $r3) -and ($p4 -eq $p3)) "rotation $r3 -> $r4; position unchanged=$($p4 -eq $p3)"

# 5. '.' raises the time scale one step; Space pauses.
& $bridge -Command timescale:86400 -TimeoutSeconds 60 | Out-Null
$s5a=Status
Press 0xBE 120
Start-Sleep -Milliseconds 400
$s5=Status
Record 'key-period-faster' $s5a $s5 ((Field $s5 's' 'Scale=([0-9.eE+-]+)') -eq '604800') "scale $(Field $s5a 's' 'Scale=([0-9.eE+-]+)') -> $(Field $s5 's' 'Scale=([0-9.eE+-]+)')"
Press 0x20 120
Start-Sleep -Milliseconds 400
$s6=Status
Record 'key-space-pause' $s5 $s6 ((Field $s6 's' 'Scale=([0-9.eE+-]+)') -eq '0') "scale -> $(Field $s6 's' 'Scale=([0-9.eE+-]+)')"
$t6=Field $s6 'u' 'TtSeconds=([0-9.eE+-]+)'
Start-Sleep -Milliseconds 800
$s6b=Status
Record 'paused-time-holds' $s6 $s6b ((Field $s6b 'u' 'TtSeconds=([0-9.eE+-]+)') -eq $t6) "tt $t6 -> $(Field $s6b 'u' 'TtSeconds=([0-9.eE+-]+)')"

# 6. Clicking the HUD 'Mars' button (UI Toolkit) travels to Mars; the pointer over the HUD blocks look input.
if($MarsButtonX -gt 0){
    & $bridge -Command timescale:86400 -TimeoutSeconds 60 | Out-Null
    FocusGame
    # Approach the button with relative motion so UI Toolkit receives pointer moves (hover) inside the HUD.
    & $qa -UnityPid $UnityPid -Action move -X ($MarsButtonX-12) -Y $MarsButtonY | Out-Null
    for($i=0;$i -lt 4;$i++){[SolarSystemInput.Focus]::Move(3,0);Start-Sleep -Milliseconds 40}
    Start-Sleep -Milliseconds 300
    $s7a=Status
    $f7a=[double](Field $s7a 'f' 'speedFactor=([0-9.eE+-]+)')
    & $qa -UnityPid $UnityPid -Action wheel -X $MarsButtonX -Y $MarsButtonY -Delta 120 | Out-Null
    Start-Sleep -Milliseconds 400
    $s7b=Status
    $f7b=[double](Field $s7b 'f' 'speedFactor=([0-9.eE+-]+)')
    Record 'hud-hover-blocks-wheel' $s7a $s7b (((Field $s7a 'o' 'pointerOverUi=(\w+)') -eq 'True') -and ($f7b -eq $f7a)) "pointerOverUi=$(Field $s7a 'o' 'pointerOverUi=(\w+)') speedFactor $f7a -> $f7b"
    & $qa -UnityPid $UnityPid -Action click -X $MarsButtonX -Y $MarsButtonY | Out-Null
    Start-Sleep -Seconds 4
    $s7=Status
    $ok=((Field $s7 't' 'target=(\w+)') -eq 'Mars') -and ((Field $s7 'm' 'CameraMode=(\w+)') -eq 'Follow')
    Record 'hud-button-mars' $s7b $s7 $ok "target=$(Field $s7 't' 'target=(\w+)') mode=$(Field $s7 'm' 'CameraMode=(\w+)')"
    & $qa -UnityPid $UnityPid -Action shot -Out (Join-Path $out '07-mars.png') | Out-Null
}
$result=[ordered]@{runId=$RunId;unityPid=$UnityPid;inputPoint=@($px,$py);gameView=@($gx,$gy,$gw,$gh);steps=$steps}
$json=$result | ConvertTo-Json -Depth 6
Set-Content -LiteralPath (Join-Path $out 'result.json') -Value $json -Encoding UTF8
$failed=@($steps | Where-Object { -not $_.passed }).Count
"steps=$($steps.Count) failed=$failed -> $out"
if($failed -gt 0){exit 1}
