using System.Diagnostics;
using System.Text.Json;
using MicMix;
using MicMix.Core;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using NAudio.Wave.SampleProviders;

internal static class Program
{
    private static readonly List<object> results = [];
    private static int failures;
    private static double last;
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--tone-helper")
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDevice(args[1]);
            using var player = new WasapiOut(device,AudioClientShareMode.Shared,true,30);
            player.Init(new SampleToWaveProvider(new Tone(double.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture),.04f)));
            player.Play(); Thread.Sleep(60000); return 0;
        }
        Test("Application exclusions normalise executable names and survive a settings snapshot",()=>
        {
            var settings=new Settings {ExcludedApplications=[" Discord.exe ","DISCORD","chrome.exe"]}; settings.Normalize();
            Check(settings.ExcludedApplications.SequenceEqual(new[]{"chrome","discord"}),"Names not normalised");
            var snapshot=settings.Snapshot(); settings.ExcludedApplications[0]="changed";
            Check(snapshot.ExcludedApplications[0]=="chrome","Mutable settings shared with worker");
            Check(ApplicationRules.NormalizeName("App.One")=="app.one" && ApplicationRules.NormalizeName("App.Two.exe")=="app.two","Dotted executable names merged");
        });
        Test("Process selection excludes trees, avoids duplicates, and suppresses unsafe ancestors",()=>
        {
            ProcessNode[] nodes=[new(1,0,"parent.exe"),new(2,1,"child.exe"),new(3,2,"Discord.exe"),new(4,0,"music.exe"),new(5,4,"music.exe"),new(6,0,"MicMix.exe"),new(7,6,"helper.exe")];
            var tree=nodes.ToDictionary(x=>x.Id);
            Check(ApplicationRules.SelectRoots([1,2,3,4,5,6,7],tree,["discord"],6).SequenceEqual(new[]{4}),"Excluded descendant or duplicate included");
            Check(ApplicationRules.SelectRoots([4,5],tree,[],6).SequenceEqual(new[]{4}),"Double capture");
            tree[2]=new(2,0,"child.exe"); tree[3]=new(3,0,"Discord.exe");
            Check(ApplicationRules.SelectRoots([2,3,4],tree,["discord","music"],6).SequenceEqual(new[]{2}),"Multiple exclusions");
        });
        Test("OFF preserves microphone; 2000 ON/OFF changes during rendering", () =>
        {
            var mixer = new AudioMixer { PcVolume = 1 };
            mixer.SetMicrophone(new Constant(.2f)); mixer.SetPc(new Constant(.3f));
            var block = new float[960]; mixer.Read(block, 0, block.Length); // fills the limiter look-ahead (2 ms)
            for (int i = 0; i < 2000; i++)
            {
                mixer.PcEnabled = i % 2 != 0; mixer.Read(block, 0, block.Length);
                Near(block[^1], mixer.PcEnabled ? .5 : .2, .00001);
                Check(block.All(x => x >= .19999), "Microphone cut during switch");
            }
        });
        Test("Silent inputs render continuous silence", () =>
        { var mix = new AudioMixer(); var b = new float[960]; Check(mix.Read(b, 0, b.Length) == b.Length && b.All(x => x == 0), "Silence"); });
        Test("Independent volumes and stereo-linked clipping protection", () =>
        {
            var mix = new AudioMixer { PcEnabled = true, MicrophoneVolume = 2, PcVolume = 2 };
            mix.SetMicrophone(new Constant(.9f)); mix.SetPc(new Constant(.9f));
            var b = new float[960]; mix.Read(b, 0, b.Length);
            Check(b.All(x => float.IsFinite(x) && Math.Abs(x) <= .980001), "Clipping"); Check(mix.Limiting, "Limiter missing");
            mix = new AudioMixer { MicrophoneVolume = .5f }; mix.SetMicrophone(new Constant(.4f)); mix.Read(b,0,b.Length); Near(b[^1], .2, .00001);
        });
        Test("NaN and infinity cannot propagate to output", () =>
        { var mix = new AudioMixer(); mix.SetMicrophone(new Constant(float.NaN)); var b = new float[960]; mix.Read(b,0,b.Length); Check(b.All(float.IsFinite), "NaN output"); });
        Test("PC source loss/reconnect preserves microphone", () =>
        {
            var mix = new AudioMixer { PcEnabled = true, PcVolume = 1 }; mix.SetMicrophone(new Constant(.1f));
            var b = new float[960];
            for(int i=0;i<100;i++)
            { mix.SetPc(new Constant(.2f)); mix.Read(b,0,b.Length); Near(b[^1],.3,.00001); mix.SetPc(null); mix.Read(b,0,b.Length); Near(b[^1],.1,.00001); }
        });
        Test("Muted PC audio is consumed, never replayed on ON", () =>
        {
            var buffer = new CaptureBuffer(WaveFormat.CreateIeeeFloatWaveFormat(48000,2));
            var data = Floats(Enumerable.Repeat(.4f, 960).ToArray()); buffer.Add(data,data.Length);
            var mix = new AudioMixer { PcVolume=1 }; mix.SetPc(buffer); var b=new float[960]; mix.Read(b,0,b.Length);
            mix.PcEnabled=true; mix.Read(b,0,b.Length); Check(b.All(x=>x==0),"Stale muted audio replayed");
        });
        foreach (int rate in new[] { 44100, 48000, 96000 })
        Test($"{rate} Hz mono to 48 kHz stereo; continuous 1 kHz signal", () =>
        {
            var source = new CaptureBuffer(WaveFormat.CreateIeeeFloatWaveFormat(rate,1)); var signal = new List<float>();
            for (int block=0;block<150;block++)
            {
                var samples=Enumerable.Range(0,rate/100).Select(i=>(float)(.2*Math.Sin(2*Math.PI*1000*(block*(rate/100)+i)/rate))).ToArray();
                var bytes=Floats(samples); source.Add(bytes,bytes.Length);
                var output=new float[960]; source.Read(output,0,output.Length);
                for(int j=0;j<output.Length;j+=2) { Near(output[j],output[j+1],.00001); signal.Add(output[j]); }
            }
            var stable = signal.Skip(4800).ToArray();
            double rms=Math.Sqrt(stable.Average(x=>(double)x*x));
            Check(rms>.12 && rms<.16,$"RMS {rms}");
            int crossings=Enumerable.Range(1,stable.Length-1).Count(i=>stable[i-1]<0 && stable[i]>=0);
            double frequency=crossings/(stable.Length/48000.0);
            Check(Math.Abs(frequency-1000)<5,$"Frequency {frequency}");
        });
        Test("Capture backlog bounded after render stall", () =>
        {
            var buffer=new CaptureBuffer(WaveFormat.CreateIeeeFloatWaveFormat(48000,2)); var data=Floats(Enumerable.Repeat(.1f,960).ToArray());
            for(int i=0;i<1000;i++) buffer.Add(data,data.Length);
            Check(buffer.DroppedBlocks>0,"Backlog unbounded"); var output=new float[48000]; buffer.Read(output,0,output.Length);
            Check(output.Skip(9600).All(x=>x==0),"More than 100 ms of queued audio");
        });
        foreach (double ppm in new[] { 300.0, -300.0, 2000.0 })
        Test($"Clock drift {ppm:+0;-0} ppm over 10 simulated minutes: no gap, stable latency", () =>
        {
            // Old fixed-ratio pipeline: a +300 ppm microphone overflowed and lost 60 ms every ~3 minutes.
            var buffer = new CaptureBuffer(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
            var bytes = Floats(Enumerable.Repeat(.25f, 2 * 1200).ToArray());
            var output = new float[960];
            double producerRate = 48000 * (1 + ppm / 1e6), produced = 0; long written = 0;
            for (int block = 0; block < 60000; block++)
            {
                produced += producerRate / 100;
                int frames = (int)(produced - written); written += frames;
                buffer.Add(bytes, frames * 8);
                buffer.Read(output, 0, output.Length);
                if (block > 300) for (int i = 0; i < output.Length; i++) if (Math.Abs(output[i] - .25f) > .001f) throw new Exception($"Gap at block {block}: {output[i]}");
            }
            Check(buffer.DroppedBlocks == 0 && buffer.Underruns <= 1, $"Dropped {buffer.DroppedBlocks}, underruns {buffer.Underruns}");
            Check(Math.Abs(buffer.LatencyMs - buffer.TargetLatencyMs) < 12 && buffer.TargetLatencyMs < 30, $"Latency {buffer.LatencyMs:F1} ms, target {buffer.TargetLatencyMs:F1} ms");
            Check(Math.Abs(buffer.CorrectionPpm - ppm) < Math.Abs(ppm) * .5 + 50, $"Correction {buffer.CorrectionPpm:F0} ppm for {ppm} ppm drift");
        });
        Test("Jittery render reads (10 ms, sometimes 30 ms) and bursty 20 ms packets: cushion adapts, gaps stop", () =>
        {
            var buffer = new CaptureBuffer(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
            var bytes = Floats(Enumerable.Repeat(.25f, 2 * 2400).ToArray());
            var random = new Random(7); var output = new float[2880];
            double available = 0; long lateGaps = 0, before = 0;
            for (int ms = 0; ms < 600_000; ms += 10)
            {
                if (ms == 120_000) before = buffer.Underruns;
                if (ms % 20 == 0) buffer.Add(bytes, 960 * 8); // 20 ms bursts
                available += 480;
                int frames = random.Next(10) == 0 ? 1440 : 480; // render occasionally catches up 30 ms at once
                if (available < frames) continue;
                available -= frames;
                buffer.Read(output, 0, frames * 2);
            }
            lateGaps = buffer.Underruns - before;
            Check(lateGaps == 0, $"{buffer.Underruns} gaps total, {lateGaps} after the first 2 minutes; target {buffer.TargetLatencyMs:F1} ms");
            Check(buffer.TargetLatencyMs <= 60, $"Cushion grew to {buffer.TargetLatencyMs:F1} ms");
        });
        Test("Concurrent capture, rendering, source replacement and toggle", () =>
        {
            var mix=new AudioMixer(); var source=new CaptureBuffer(WaveFormat.CreateIeeeFloatWaveFormat(48000,2)); mix.SetMicrophone(source);
            var bytes=Floats(Enumerable.Repeat(.1f,960).ToArray());
            Parallel.Invoke(()=> {for(int i=0;i<3000;i++)source.Add(bytes,bytes.Length);},
                ()=> {var b=new float[960];for(int i=0;i<3000;i++) {mix.Read(b,0,b.Length);Check(b.All(float.IsFinite),"Invalid output");}},
                ()=> {for(int i=0;i<3000;i++) {mix.PcEnabled=i%2==0;mix.SetPc(i%2==0?source:null);}});
        });
        Test("Settings and negative monitor position survive restart", () =>
        {
            var folder=Path.Combine(Path.GetTempPath(),"MicMix-tests-"+Guid.NewGuid());Directory.CreateDirectory(folder);
            try
            {
                var store=new SettingsStore(Path.Combine(folder,"settings.json"));
                var settings=new Settings { OverlayX=-1700,OverlayY=240,PcEnabled=true,MicrophoneId="physical-id",SystemDeviceId="speaker-id",OutputDeviceId="virtual-id",Hotkey="Ctrl+Shift+F8",MicrophoneVolume=.7f,PcVolume=.25f,OverlayMode="Applications" };
                Check(store.Save(settings),"Save failed");Check(JsonSerializer.Serialize(new SettingsStore(store.Path).Load())==JsonSerializer.Serialize(settings),"Roundtrip mismatch");
                File.WriteAllText(store.Path,"broken json"); Check(store.Load().Hotkey=="F8" && store.LastError!=null,"Corruption recovery failed");
            }
            finally {Directory.Delete(folder,true);}
        });
        Test("Damaged settings are set aside and the previous save is restored; deleting them resets", () =>
        {
            var folder=Path.Combine(Path.GetTempPath(),"MicMix-tests-"+Guid.NewGuid());Directory.CreateDirectory(folder);
            try
            {
                var store=new SettingsStore(Path.Combine(folder,"settings.json"));
                store.Save(new Settings{Hotkey="F4"});store.Save(new Settings{Hotkey="F4",PcVolume=2});
                foreach(string damage in new[]{"broken json","",new string('\0',600),"null"})
                {
                    File.WriteAllText(store.Path,damage);var restored=store.Load();
                    Check(restored.Hotkey=="F4"&&store.LastError!=null,"Backup not restored");
                    Check(File.ReadAllText(store.Path+".corrupt")==damage,"Damaged file lost");
                    Check(new SettingsStore(store.Path).Load().Hotkey=="F4","Restored settings lost after a crash");
                    Check(store.Save(restored)&&store.LastError==null,"Save after recovery");
                }
                File.Delete(store.Path);Check(store.Load().Hotkey=="F8"&&store.LastError==null,"Manual reset broken");
            }
            finally {Directory.Delete(folder,true);}
        });
        Test("Look-ahead limiter: ceiling respected, no gain step on a sudden peak, unity gain below it", () =>
        {
            var limiter=new PeakLimiter();var random=new Random(3);
            for(int i=0;i<200000;i++)
            {
                float l=(float)(random.NextDouble()*8-4)*(i/2000%3==0?1:.1f),r=l*.5f;float gain=limiter.Process(ref l,ref r);
                Check(Math.Abs(l)<=.98f&&gain<=1,"Ceiling");
            }
            limiter=new PeakLimiter();float previous=1,largest=0;
            for(int i=0;i<2000;i++)
            {
                float x=i<1000?.5f:3f,y=x,raw=i-(PeakLimiter.Lookahead-1)<1000?.5f:3f;float gain=limiter.Process(ref x,ref y);
                largest=Math.Max(largest,Math.Abs(gain-previous));previous=gain;
                if(i>=PeakLimiter.Lookahead)Check(raw*gain<=.98001f,$"Peak reached the safety clamp at {i}: {raw*gain}");
                if(i<1000&&i>=PeakLimiter.Lookahead)Near(x,.5,.00001);
            }
            Check(largest<.01,$"Gain step {largest}");
        });
        Test("Voice lowers PC audio, then it comes back; noise, clicks and a muted microphone do not", () =>
        {
            double Pc(AudioMixer mix,double seconds)
            {   // Microphone and PC on opposite signs of the stereo image: the difference isolates the PC branch.
                var b=new float[960];double sum=0;int n=(int)(seconds*100);
                for(int i=0;i<n;i++){mix.Read(b,0,b.Length);if(i>=n-10)for(int j=0;j<960;j+=2)sum+=Math.Abs(b[j]-b[j+1]);}
                return sum/4800;
            }
            AudioMixer Create(ISampleProvider mic){var m=new AudioMixer{PcEnabled=true,PcVolume=1,DuckingEnabled=true,DuckingLevel=.25f};m.SetMicrophone(mic);m.SetPc(new LeftOnly(.4f));return m;}
            var voice=new Voice();var mixer=Create(voice);
            Near(Pc(mixer,1),.4,.005);Check(!mixer.Ducking,"Ducked in silence");
            voice.Amplitude=.1f;Near(Pc(mixer,.5),.1,.01);Check(mixer.Ducking,"Voice not detected");
            Near(Pc(mixer,20),.1,.01); // long speech with syllable pauses
            voice.Amplitude=0;Near(Pc(mixer,.3),.1,.01);Near(Pc(mixer,3),.4,.01);
            voice.Amplitude=.1f;mixer.MicrophoneVolume=0;Near(Pc(mixer,3),.4,.01);mixer.MicrophoneVolume=1;Near(Pc(mixer,1),.1,.01);
            mixer.DuckingEnabled=false;Near(Pc(mixer,3),.4,.01);
            mixer=Create(new Noise(.02f));Pc(mixer,15);Near(Pc(mixer,2),.4,.01); // steady fan noise, about -40 dBFS
            mixer=Create(new Clicks());Near(Pc(mixer,5),.4,.01);
        });
        Test("Loud video neither covers nor lowers the voice; quiet PC audio is untouched", () =>
        {
            // Returns the 200 Hz (voice) and 1000 Hz (video) amplitudes in the mix, after 5 s.
            (double Voice,double Video) Measure(float voice,float video,bool level)
            {
                var mix=new AudioMixer{PcEnabled=true,MicrophoneVolume=2,PcVolume=2,LevelPc=level};mix.SetMicrophone(new Tone(200,voice));mix.SetPc(new Tone(1000,video));
                var b=new float[960];double vs=0,vc=0,ps=0,pc=0;int t=0;
                for(int block=0;block<1000;block++){mix.Read(b,0,b.Length);if(block>=500)for(int j=0;j<960;j+=2,t++)
                {double x=2*Math.PI*200*t/48000,y=2*Math.PI*1000*t/48000;vs+=b[j]*Math.Sin(x);vc+=b[j]*Math.Cos(x);ps+=b[j]*Math.Sin(y);pc+=b[j]*Math.Cos(y);}}
                return (2*Math.Sqrt(vs*vs+vc*vc)/t,2*Math.Sqrt(ps*ps+pc*pc)/t);
            }
            var before=Measure(.1f,1,false);Check(before.Voice<.17&&before.Video>.7,$"Problem not reproduced: {before}");
            var after=Measure(.1f,1,true);Near(after.Voice,.2,.005);Check(after.Video>.12&&after.Video<=.2,$"Video {after.Video}");
            var quiet=Measure(.1f,.04f,true);Near(quiet.Video,.08,.002);Near(quiet.Voice,.2,.002);
            // A sudden start must not push the voice down either.
            var mixer=new AudioMixer{PcEnabled=true,PcVolume=2,LevelPc=true};mixer.SetMicrophone(new Constant(.2f));var block2=new float[960];
            for(int i=0;i<20;i++)mixer.Read(block2,0,960);mixer.SetPc(new Tone(1000,1));
            for(int i=0;i<50;i++){mixer.Read(block2,0,960);Check(!mixer.Limiting,"Voice lowered by a sudden loud video");}
        });
        Test("Audio thread priority is raised by Windows, then given back", () =>
        {
            int raised=0,restored=0;bool accepted=false;
            var thread=new Thread(()=>{accepted=AudioThread.Boost("Pro Audio");raised=CurrentPriority();AudioThread.Restore();restored=CurrentPriority();});thread.Start();thread.Join();
            if(!accepted){Console.WriteLine("SKIP: MMCSS unavailable in this session");return;}
            Check(raised>restored+5,$"Priority {raised}, then {restored}");
        });
        Test("Device inventory matches Windows and stays fast", () =>
        {
            // Build servers have no audio service: nothing to compare there.
            try{using var probe=new MMDeviceEnumerator();probe.EnumerateAudioEndPoints(DataFlow.All,DeviceState.Active);}catch(Exception ex){Console.WriteLine("SKIP: no Windows audio service — "+ex.Message);return;}
            Devices.Read();var watch=Stopwatch.StartNew();var inventory=Devices.Read();watch.Stop();
            using var enumerator=new MMDeviceEnumerator();
            foreach(var (flow,list) in new[]{(DataFlow.Render,inventory.Outputs),(DataFlow.Capture,inventory.Microphones)})
                Check(enumerator.EnumerateAudioEndPoints(flow,DeviceState.Active).Select(x=>x.ID+"|"+x.FriendlyName).SequenceEqual(list.Select(x=>x.Id+"|"+x.Name)),"Inventory differs from NAudio");
            Console.WriteLine($"Inventory: {inventory.Outputs.Length+inventory.Microphones.Length} endpoints in {watch.Elapsed.TotalMilliseconds:F0} ms");
            Check(watch.ElapsedMilliseconds<500,$"Inventory took {watch.ElapsedMilliseconds} ms");
        });
        Test("Update: only a newer, verifiable MicMix.exe from the project's releases is accepted", () =>
        {
            string hash=new('a',64);
            string Release(string tag,string name="MicMix.exe",string url="https://github.com/Delta-001/MicMix/releases/download/v9/MicMix.exe",string? digest=null)=>
                JsonSerializer.Serialize(new{tag_name=tag,assets=new[]{new{name="notes.txt",size=1L,digest="",browser_download_url=""},new{name,size=1000L,digest=digest??"sha256:"+hash,browser_download_url=url}}});
            var current=new Version(1,9,0,0);
            foreach(string tag in new[]{"v1.9.0","v1.8.9","1.9","v0.99.9"})Check(UpdatePackage.Parse(Release(tag),current)==null,"Not newer: "+tag);
            var update=UpdatePackage.Parse(Release("v1.10.0"),current);Check(update!=null&&update.Version==new Version(1,10,0)&&update.Sha256==hash&&update.Size==1000,"1.10 is newer than 1.9");
            foreach(string bad in new[]{Release("latest"),Release("v2.0.0",name:"Other.exe"),Release("v2.0.0",digest:""),Release("v2.0.0",digest:"md5:"+hash),
                Release("v2.0.0",url:"https://example.com/MicMix.exe"),Release("v2.0.0",url:"http://github.com/Delta-001/MicMix/releases/download/v2/MicMix.exe"),Release("v2.0.0",url:"https://github.com/Someone/MicMix/releases/download/v2/MicMix.exe")})
                Throws<InvalidDataException>(()=>UpdatePackage.Parse(bad,current),"Accepted: "+bad);
        });
        Test("Update: altered or truncated downloads are deleted, the swap keeps a way back", () =>
        {
            var folder=Path.Combine(Path.GetTempPath(),"MicMix-tests-"+Guid.NewGuid());Directory.CreateDirectory(folder);
            try
            {
                var content=new byte[700_000];new Random(1).NextBytes(content);string exe=Path.Combine(folder,"MicMix.exe"),downloaded=exe+".new";
                var update=new UpdateInfo(new(2,0,0),new("https://github.com/x"),content.Length,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant());
                void Download(byte[] served){using var client=new System.Net.Http.HttpClient(new Served(served));UpdatePackage.DownloadAsync(client,update,downloaded,x=>last=x).GetAwaiter().GetResult();}
                var altered=(byte[])content.Clone();altered[350_000]^=1;
                foreach(var bad in new[]{altered,content[..^1],[..content,0],[]}){Throws<InvalidDataException>(()=>Download(bad),"Bad download accepted");Check(!File.Exists(downloaded),"Bad download kept");}
                Download(content);Near(last,1,0);Check(File.ReadAllBytes(downloaded).SequenceEqual(content),"Download differs");
                File.WriteAllText(exe,"previous");File.WriteAllText(exe+".old","older");
                UpdatePackage.Swap(exe,downloaded);Check(File.ReadAllBytes(exe).SequenceEqual(content)&&File.ReadAllText(exe+".old")=="previous"&&!File.Exists(downloaded),"Swap");
                UpdatePackage.Restore(exe);Check(File.ReadAllText(exe)=="previous","Restore");
                Throws<FileNotFoundException>(()=>UpdatePackage.Swap(exe,downloaded),"Missing download");Check(File.ReadAllText(exe)=="previous","Executable lost after a failed swap");
                File.WriteAllText(exe+".old","");File.WriteAllText(downloaded,"");UpdatePackage.CleanUp(exe);Check(Directory.GetFiles(folder).Length==1,"Leftovers");
            }
            finally {Directory.Delete(folder,true);}
        });
        Test("Saved device loss never silently selects a different microphone", () =>
        {
            AudioDevice[] devices=[new("a","Micro A",false,""),new("b","Micro B",false,""),new("v","CABLE Output",true,"")];
            Check(Devices.Resolve(devices,"missing","b",true)==null,"Wrong mic selected");
            Check(Devices.Resolve(devices,"","b",true)?.Id=="b","Default not followed");
            Check(Devices.Resolve(devices,"","v",true)?.Id=="a","Virtual feedback source chosen");
        });
        Test("Global hotkey registration, conflict, invalid change and release", () =>
        {
            using(var first=new GlobalHotkey())
            using(var second=new GlobalHotkey())
            {
                Check(first.TrySet("Ctrl+Shift+F11",out var error),error);
                Check(!second.TrySet("Ctrl+Shift+F11",out _),"Conflict unreported");
                Check(!first.TrySet("invalid hotkey",out _),"Invalid accepted");
                Check(!second.TrySet("Ctrl+Shift+F11",out _),"Old binding lost on failure");
                Check(first.TrySet("Ctrl+Shift+F12",out error),error);
                Check(second.TrySet("Ctrl+Shift+F11",out error),error);
            }
            using var third=new GlobalHotkey(); Check(third.TrySet("Ctrl+Shift+F11",out _),"Binding not released");
        });
        if(args.Contains("--hardware")) Hardware();
        string report=args.FirstOrDefault(x=>x.EndsWith(".json",StringComparison.OrdinalIgnoreCase))??"test-results.json";
        File.WriteAllText(report,JsonSerializer.Serialize(new {timestamp=DateTimeOffset.Now,failures,results},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"{results.Count-failures}/{results.Count} passed; report: {Path.GetFullPath(report)}");
        return failures==0?0:1;
    }
    private static void Hardware()
    {
        var devices=Devices.Read(); Console.WriteLine(JsonSerializer.Serialize(devices,new JsonSerializerOptions{WriteIndented=true}));
        Test("Live engine handles missing output without crashing",()=>
        {using var engine=new AudioEngine(new Settings{OutputDeviceId="missing-test-endpoint"});Thread.Sleep(2300);Check(!engine.Status.OutputRunning,"Unexpected output");});
        if(!devices.Outputs.Any(x=>x.Virtual)) { Console.WriteLine("SKIP: live virtual cable tests — no virtual render endpoint"); return; }
        Test("Live WASAPI startup, 40 toggles, missing microphone and reconnect",()=>
        {
            string destinationId=devices.Outputs.First(x=>x.Virtual).Id;
            var settings=new Settings {OutputDeviceId=destinationId,FilterApplications=false};using var engine=new AudioEngine(settings);
            WaitFor(()=>engine.Status.OutputRunning&&engine.Status.MicrophoneRunning&&engine.Status.PcRunning,engine);
            long before=engine.Mixer.FramesRendered;
            for(int i=0;i<40;i++){settings.PcEnabled=i%2!=0;engine.Update(settings);Thread.Sleep(50);}
            Check(engine.Mixer.FramesRendered>before+48000,"Render did not progress");
            settings.MicrophoneId="missing-test-endpoint";engine.Update(settings);WaitFor(()=>!engine.Status.MicrophoneRunning,engine);
            settings.MicrophoneId="";engine.Update(settings);WaitFor(()=>engine.Status.MicrophoneRunning,engine);
            settings.SystemDeviceId="missing-test-endpoint";engine.Update(settings);WaitFor(()=>!engine.Status.PcRunning,engine);Check(engine.Status.MicrophoneRunning,"Mic lost with PC source");
            settings.SystemDeviceId="";engine.Update(settings);WaitFor(()=>engine.Status.PcRunning,engine);
            settings.OutputDeviceId="missing-test-endpoint";engine.Update(settings);WaitFor(()=>!engine.Status.OutputRunning,engine);
            settings.OutputDeviceId=destinationId;engine.Update(settings);WaitFor(()=>engine.Status.OutputRunning&&engine.Status.MicrophoneRunning,engine);
        });
        Test("Real WASAPI render/loopback verifies mic tone OFF, mixed tones ON, mic tone OFF",()=>
        {
            using var enumerator = new MMDeviceEnumerator();
            using var destination = enumerator.GetDevice(devices.Outputs.First(x=>x.Virtual).Id);
            using var monitorDevice = enumerator.GetDevice(destination.ID);
            using var monitor = new WasapiLoopbackCapture(monitorDevice);
            Check(monitor.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat && monitor.WaveFormat.BitsPerSample == 32,"Test expects float loopback");
            double sum=0; long count=0; var sync=new object();
            monitor.DataAvailable+=(_,e)=> {lock(sync){for(int i=0;i<e.BytesRecorded;i+=4){float value=BitConverter.ToSingle(e.Buffer,i);sum+=(double)value*value;count++;}}};
            var mixer = new AudioMixer{PcVolume=1};mixer.SetMicrophone(new Tone(1000,.03f));mixer.SetPc(new Tone(3000,.04f));
            using var player=new WasapiOut(destination,AudioClientShareMode.Shared,true,30);
            player.Init(new SampleToWaveProvider(mixer));monitor.StartRecording();player.Play();
            double Measure(bool on)
            {mixer.PcEnabled=on;Thread.Sleep(250);lock(sync){sum=0;count=0;}Thread.Sleep(650);lock(sync){Check(count>4800,"No loopback frames");return Math.Sqrt(sum/count);}}
            double off=Measure(false),on=Measure(true),offAgain=Measure(false);
            Console.WriteLine($"Hardware RMS: OFF={off:F5}, ON={on:F5}, OFF again={offAgain:F5}");
            Check(off>.005,"Microphone reference tone absent");Check(on>off*1.3,"PC tone not added");Near(offAgain,off,.003);
            player.Stop();monitor.StopRecording();
        });
        Test("Windows per-app capture: two real processes, multiple exclusions, live reinclusion, process restart",()=>
        {
            string destinationId=devices.Outputs.First(x=>x.Name.Contains("Voicemeeter",StringComparison.OrdinalIgnoreCase)).Id;
            string host=Path.Combine(AppContext.BaseDirectory,"MicMix.Tests.exe");
            string hostA=Path.Combine(AppContext.BaseDirectory,"MicMix.TestExcluded.exe"),hostB=Path.Combine(AppContext.BaseDirectory,"MicMix.TestAllowed.exe");
            File.Copy(host,hostA,true); File.Copy(host,hostB,true);
            Process Start(string path,string frequency)
            {
                var info=new ProcessStartInfo(path){UseShellExecute=false,CreateNoWindow=true};
                info.ArgumentList.Add("--tone-helper");info.ArgumentList.Add(destinationId);info.ArgumentList.Add(frequency);
                return Process.Start(info)??throw new Exception("Helper failed to start");
            }
            using var a=Start(hostA,"1000"); using var b=Start(hostB,"3000");
            Process? restarted=null;
            try
            {
                Thread.Sleep(700);
                using var catalog=new ApplicationCatalog();
                var inventory=catalog.Read(devices.Outputs);
                Check(inventory.AudioPids.Contains(a.Id)&&inventory.AudioPids.Contains(b.Id),"New sessions absent from catalog");
                using var capture=new ApplicationCapture(int.MaxValue);
                ApplicationSnapshot Snapshot(int aPid) { var tree=ProcessTree.Read(); return new(tree,[aPid,b.Id],[]); }
                var snapshot=Snapshot(a.Id);
                string[] blocked=["MicMix.TestExcluded"];
                capture.Reconcile(snapshot,blocked);
                double[] Measure()
                {
                    var buffer=new float[960];var sums=new double[2];var watch=Stopwatch.StartNew();int blocks=0;
                    while(watch.ElapsedMilliseconds<1500)
                    {
                        capture.Read(buffer,0,buffer.Length);
                        if(watch.ElapsedMilliseconds>600)
                        {
                            for(int f=0;f<2;f++)
                            {
                                double real=0,imag=0;double frequency=f==0?1000:3000;
                                for(int j=0;j<480;j++){double phase=2*Math.PI*frequency*j/48000;real+=buffer[2*j]*Math.Cos(phase);imag+=buffer[2*j]*Math.Sin(phase);}
                                sums[f]+=2*Math.Sqrt(real*real+imag*imag)/480;
                            }
                            blocks++;
                        }
                        Thread.Sleep(10);
                    }
                    return sums.Select(x=>x/Math.Max(1,blocks)).ToArray();
                }
                var excluded=Measure();Console.WriteLine($"Process filter blocked A: A={excluded[0]:F5}, B={excluded[1]:F5}; {capture.Detail}");
                Check(capture.Healthy,"Capture activation failed: "+capture.Detail);
                Check(excluded[0]<.002&&excluded[1]>.01,"Excluded process leaked or allowed process missing");
                capture.Reconcile(snapshot,[]);var included=Measure();
                Console.WriteLine($"Process filter included both: A={included[0]:F5}, B={included[1]:F5}");
                Check(included.All(x=>x>.01),"Reinclusion failed");
                capture.Reconcile(snapshot,["MicMix.TestExcluded","MicMix.TestAllowed"]);var allBlocked=Measure();
                Check(allBlocked.All(x=>x<.002),"Multiple exclusions leaked");
                a.Kill();a.WaitForExit();restarted=Start(hostA,"1000");Thread.Sleep(500);
                capture.Reconcile(Snapshot(restarted.Id),blocked);var afterRestart=Measure();
                Check(afterRestart[0]<.002&&afterRestart[1]>.01,"Name rule lost after PID change");
            }
            finally
            {
                foreach(var child in new[]{a,b,restarted}) if(child!=null) {if(!child.HasExited){child.Kill();child.WaitForExit();}}
                restarted?.Dispose();
            }
        });
    }
    private static void WaitFor(Func<bool> predicate,AudioEngine engine)
    {var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<10000){if(predicate())return;Thread.Sleep(100);}throw new Exception(engine.Status + "\n" + engine.DiagnosticDetail);}
    private static void Test(string name,Action action)
    {var sw=Stopwatch.StartNew();try{action();Console.WriteLine("PASS "+name);results.Add(new{name,passed=true,ms=sw.ElapsedMilliseconds});}catch(Exception ex){failures++;Console.WriteLine("FAIL "+name+": "+ex.Message);results.Add(new{name,passed=false,error=ex.ToString(),ms=sw.ElapsedMilliseconds});}}
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    private static void Throws<T>(Action action,string message)where T:Exception{try{action();}catch(T){return;}throw new Exception(message);}
    private sealed class Served(byte[] content):System.Net.Http.HttpMessageHandler
    {protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken token)=>Task.FromResult(new System.Net.Http.HttpResponseMessage{Content=new System.Net.Http.ByteArrayContent(content)});}
    private static void Near(double actual,double expected,double tolerance)=>Check(Math.Abs(actual-expected)<=tolerance,$"{actual} != {expected}");
    private static byte[] Floats(float[] data){var bytes=new byte[data.Length*4];Buffer.BlockCopy(data,0,bytes,0,bytes.Length);return bytes;}
    private sealed class Constant(float value):ISampleProvider
    {public WaveFormat WaveFormat=>WaveFormat.CreateIeeeFloatWaveFormat(48000,2);public int Read(float[] buffer,int offset,int count){Array.Fill(buffer,value,offset,count);return count;}}
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    private static int CurrentPriority(){uint id=GetCurrentThreadId();using var process=Process.GetCurrentProcess();return process.Threads.Cast<ProcessThread>().First(x=>x.Id==id).CurrentPriority;}
    private abstract class Generated:ISampleProvider
    {
        private long frame;
        public WaveFormat WaveFormat=>WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
        protected abstract float Next(long frame);
        public int Read(float[] buffer,int offset,int count){for(int i=0;i<count;i+=2)buffer[offset+i]=buffer[offset+i+1]=Next(frame++);return count;}
    }
    // 200 Hz bursts of 250 ms separated by 100 ms pauses, like syllables.
    private sealed class Voice:Generated
    { public float Amplitude;protected override float Next(long f)=>f%16800<12000?Amplitude*(float)Math.Sin(2*Math.PI*200*f/48000):0; }
    private sealed class Noise(float amplitude):Generated
    { private readonly Random random=new(5);protected override float Next(long f)=>amplitude*(float)(random.NextDouble()*2-1); }
    // Loud 5 ms clicks, four per second.
    private sealed class Clicks:Generated
    { protected override float Next(long f)=>f%12000<240?.5f*(float)Math.Sin(2*Math.PI*3000*f/48000):0; }
    private sealed class LeftOnly(float value):ISampleProvider
    {public WaveFormat WaveFormat=>WaveFormat.CreateIeeeFloatWaveFormat(48000,2);public int Read(float[] buffer,int offset,int count){for(int i=0;i<count;i+=2){buffer[offset+i]=value;buffer[offset+i+1]=0;}return count;}}
    private sealed class Tone(double frequency,float amplitude):ISampleProvider
    {
        private long frame;
        public WaveFormat WaveFormat=>WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
        public int Read(float[] buffer,int offset,int count)
        {for(int i=0;i<count;i+=2){float value=amplitude*(float)Math.Sin(2*Math.PI*frequency*frame++/48000);buffer[offset+i]=value;buffer[offset+i+1]=value;}return count;}
    }
}
