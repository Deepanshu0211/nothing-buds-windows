using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Text.Json;

namespace NothingBuds.Services;

internal sealed class CameraControls : IDisposable
{
    private const string Host = "https://studio.invalid/";
    private const string Bundle = "https://cdn.jsdelivr.net/npm/@mediapipe/tasks-vision@0.10.14/";
    private readonly CancellationTokenSource stop = new();
    private CoreWebView2Controller? controller;
    internal event Action<string>? Frame;
    private bool preview, ready;
    internal void SetPreview(bool enabled)
    {
        preview = enabled;
        if (ready && controller != null)
            controller.CoreWebView2.PostWebMessageAsString(enabled ? "show" : "hide");
    }
    internal async Task Start(IntPtr hwnd, bool head, bool hand, string cameraName, string cameraId, Action<float?, string> changed)
    {
        var token = stop.Token;
        Task Asset(string local, string path, string hash) => LocalModels.Fetch(local, Bundle + path, hash, 0, token);
        Task Model(string type, long bytes) => LocalModels.Fetch(type + ".task",
            $"https://storage.googleapis.com/mediapipe-models/{type}/{type}/float16/1/{type}.task", null, bytes, token);
        await Task.WhenAll(
            Asset("vision.js", "vision_bundle.mjs", "538oH5YZFQ2TcCPDVbrhcOkSDjueQ/HiOip77gcZdmk="),
            Asset("vision_wasm_internal.js", "wasm/vision_wasm_internal.js", "lEDPDMDOohgA4xWB7DKu7cxfv530UJeWu8fT+Z5Sq5w="),
            Asset("vision_wasm_internal.wasm", "wasm/vision_wasm_internal.wasm", "+CqObAXgikTMn55+xfhFk1vLsbFQDr6ML0gS+04pF9w="),
            head ? Model("face_landmarker", 3758596) : Task.CompletedTask,
            hand ? Model("hand_landmarker", 7819105) : Task.CompletedTask);
        await File.WriteAllTextAsync(Path.Combine(LocalModels.Root, "camera.html"), Page, token);
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(LocalModels.Root, "..", "VisionCache"));
        token.ThrowIfCancellationRequested();
        var options = env.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        var view = await env.CreateCoreWebView2ControllerAsync(hwnd, options);
        if (token.IsCancellationRequested) { view.Close(); return; }
        controller = view;
        view.IsVisible = true;
        view.Bounds = new System.Drawing.Rectangle(0, 0, 1, 1);
        var web = view.CoreWebView2;
        web.Settings.AreDevToolsEnabled = false;
        web.Settings.AreDefaultContextMenusEnabled = false;
        web.SetVirtualHostNameToFolderMapping("studio.invalid", LocalModels.Root, CoreWebView2HostResourceAccessKind.DenyCors);
        web.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Host + "camera.html?", StringComparison.Ordinal);
        web.PermissionRequested += (_, e) =>
        {
            e.SavesInProfile = false;
            e.State = e.Uri.StartsWith(Host, StringComparison.Ordinal) && e.PermissionKind == CoreWebView2PermissionKind.Camera && !token.IsCancellationRequested
                ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
        };
        web.WebMessageReceived += (sender, e) =>
        {
            if (token.IsCancellationRequested || !e.Source.StartsWith(Host, StringComparison.Ordinal)) return;
            using var data = JsonDocument.Parse(e.WebMessageAsJson);
            var msg = data.RootElement;
            if (msg.TryGetProperty("ready", out _)) { ready = true; SetPreview(preview); return; }
            if (preview && msg.TryGetProperty("frame", out var frame) && frame.ValueKind == JsonValueKind.String)
                Frame?.Invoke(frame.GetString()!);
            float? yaw = msg.TryGetProperty("yaw", out var value) && value.ValueKind == JsonValueKind.Number ? Math.Clamp(value.GetSingle(), -1, 1) : null;
            changed(yaw, msg.GetProperty("action").GetString() ?? "");
        };
        // WebView2 hides device names until permission is granted. Scope this to
        // the private local tracking page and release it when tracking stops.
        var profile = web.Profile;
        if (cameraName.Length > 0)
        {
            await profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Camera, Host, CoreWebView2PermissionState.Allow);
            if (token.IsCancellationRequested) { ResetPermission(profile); return; }
            _profile = profile;
        }
        var usb = System.Text.RegularExpressions.Regex.Match(cameraId, @"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        string hardware = usb.Success ? usb.Groups[1].Value + ":" + usb.Groups[2].Value : "";
        web.Navigate(Host + "camera.html?mode=" + (head ? "face" : "") + (hand ? "hand" : "") +
            "&device=" + Uri.EscapeDataString(cameraName) + "&usb=" + hardware);
    }
    private CoreWebView2Profile? _profile;
    private static async void ResetPermission(CoreWebView2Profile profile)
    {
        try { await profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Camera, Host, CoreWebView2PermissionState.Default); }
        catch (Exception ex) { Log.Info($"Camera permission reset: {ex.GetType().Name}"); }
    }
    private void ReleasePermission()
    {
        if (_profile is not {} profile) return;
        _profile = null;
        ResetPermission(profile);
    }
    public void Dispose() { ReleasePermission(); stop.Cancel(); controller?.Close(); controller = null; }
    private const string Page = """
    <!doctype html><meta http-equiv="Content-Security-Policy" content="default-src 'self'; script-src 'self' 'unsafe-inline' 'wasm-unsafe-eval' 'unsafe-eval'; media-src 'self' blob:; worker-src 'self' blob:">
    <video muted playsinline></video><script type=module>
    let preview=false;
    chrome.webview.addEventListener('message',e=>preview=e.data==='show');
    chrome.webview.postMessage({ready:true});
    const send=(action,yaw=null,frame=null)=>chrome.webview.postMessage({action,yaw,frame});
    try{
      const {FaceLandmarker,HandLandmarker}=await import('./vision.js');
      const files={wasmLoaderPath:location.origin+'/vision_wasm_internal.js',wasmBinaryPath:location.origin+'/vision_wasm_internal.wasm'};
      const options=type=>({baseOptions:{modelAssetPath:location.origin+'/'+type+'.task'},runningMode:'VIDEO'});
      const params=new URLSearchParams(location.search);
      const mode=params.get('mode');
      const face=mode.includes('face')?await FaceLandmarker.createFromOptions(files,{...options('face_landmarker'),outputFacialTransformationMatrixes:true}):null;
      const hand=mode.includes('hand')?await HandLandmarker.createFromOptions(files,options('hand_landmarker')):null;
      const video=document.querySelector('video');
      const constraints={width:640,height:360,frameRate:15};
      const requested=params.get('device');
      if(requested){
        const normalize=s=>s.toLowerCase().replace(/\s*\([0-9a-f]{4}:[0-9a-f]{4}\)$/,'').trim();
        const devices=(await navigator.mediaDevices.enumerateDevices()).filter(d=>d.kind==='videoinput');
        const usb=params.get('usb').toLowerCase();
        let matches=devices.filter(d=>normalize(d.label)===normalize(requested));
        if(usb && matches.some(d=>d.label.toLowerCase().includes(usb)))
          matches=matches.filter(d=>d.label.toLowerCase().includes(usb));
        if(matches.length!==1 || !matches[0].deviceId)throw new Error('missing');
        constraints.deviceId={exact:matches[0].deviceId};
      }
      video.srcObject=await navigator.mediaDevices.getUserMedia({video:constraints,audio:false});
      video.srcObject.getVideoTracks()[0].onended=()=>send('missing');
      await video.play();
      const canvas=document.createElement('canvas'),ctx=canvas.getContext('2d');
      canvas.width=384;canvas.height=216;
      let lastDraw=-1000,feedback='',until=0;
      function draw(time,facePoints,points,yaw,action){
        if(action){feedback=action;until=time+850}
        if(!preview || time-lastDraw<95)return null;
        lastDraw=time;
        const w=384,h=216,scale=Math.min(w/video.videoWidth,h/video.videoHeight);
        const vw=video.videoWidth*scale,vh=video.videoHeight*scale,x=(w-vw)/2,y=(h-vh)/2;
        ctx.fillStyle='#090909';ctx.fillRect(0,0,w,h);
        ctx.save();ctx.translate(w,0);ctx.scale(-1,1);
        ctx.drawImage(video,x,y,vw,vh);
        function stroke(p,ids,color){
          ctx.beginPath();ctx.strokeStyle=color;ctx.lineWidth=2;
          ids.forEach((i,j)=>ctx[j?'lineTo':'moveTo'](x+p[i].x*vw,y+p[i].y*vh));
          ctx.stroke();
        }
        function dot(p,color){
          ctx.beginPath();ctx.fillStyle=color;ctx.arc(x+p.x*vw,y+p.y*vh,3,0,Math.PI*2);ctx.fill();
        }
        if(facePoints?.length>=468){
          stroke(facePoints,[10,338,284,454,397,152,172,234,54,109,10],'#7af8d3');
          for(const i of [33,263,1])dot(facePoints[i],'white');
        }
        if(points){
          for(const finger of [[0,1,2,3,4],[0,5,6,7,8],[5,9,10,11,12],[9,13,14,15,16],[13,17,18,19,20],[17,0]])
            stroke(points,finger,'#ffd077');
          for(const i of [0,4,8,12,16,20])dot(points[i],'white');
        }
        ctx.restore();
        const names={play:'Play / pause',next:'Next',prev:'Previous'};
        const labels=[];
        if(face)labels.push(yaw==null?'No face':'Head '+Math.round(yaw/1.45*180/Math.PI)+'°');
        if(hand)labels.push(time<until?'Sent: '+names[feedback]:!points?'No hand':!armed?'Lower hand':pose?names[pose]+' '+Math.min(6,count)+'/6':'Hand');
        ctx.font='bold 15px Segoe UI';ctx.fillStyle='#000b';
        ctx.fillRect(0,h-30,w,30);ctx.fillStyle='white';ctx.fillText(labels.join('   ·   '),12,h-10);
        return canvas.toDataURL('image/jpeg',.78).split(',')[1];
      }
      let pose='',count=0,armed=true,cool=0,absent=0,last=-1;
      function update(){
        try{
          if(last===video.currentTime){setTimeout(update,80);return}
          last=video.currentTime;
          const time=performance.now();
          const result=face?.detectForVideo(video,time);
          const a=result?.facialTransformationMatrixes[0]?.data;
          const yaw=a?Math.atan2(a[8],a[10])*1.45:null;
          let action='';
          const points=hand?.detectForVideo(video,time).landmarks[0];
          if(points){
            absent=0;
            const pattern=[8,12,16,20].map(i=>points[i].y<points[i-2].y-.025?1:0).join('');
            const current=({1111:'play',1100:'next',1000:'prev'})[pattern]||'';
            count=current===pose?count+1:1;pose=current;
            if(armed && current && count>=6 && time>cool){armed=false;action=current;cool=time+1500}
          }else{pose='';count=0;if(++absent>=4)armed=true}
          let image=null;
          try{image=draw(time,result?.faceLandmarks[0],points,yaw,action)}catch{preview=false}
          send(action,yaw,image);setTimeout(update,75);
        }catch{send('error')}
      }
      update();
    }catch(e){send(e.message==='missing'||e.name==='OverconstrainedError'||e.name==='NotFoundError'?'missing':'error')}
    </script>
    """;
}
