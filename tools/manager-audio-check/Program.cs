using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using Imlight.Setup;
using System.Text.Json;

AppBuilder.Configure<VerifyApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
void Check(bool condition, string name) {
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}
void Until(Func<bool> predicate, string name) {
    if (!SpinWait.SpinUntil(predicate, 3000)) throw new InvalidOperationException("Timed out: " + name);
}
var dir = Path.Combine(Path.GetTempPath(), "imlight-audio-check-" + Guid.NewGuid());
Directory.CreateDirectory(dir);
try {
    UiSounds.SuppressPlaybackForTests = true;
    UiSounds.FeedMixerWhenSuppressedForTests = true;
    long ms = 1000;
    UiSounds.ClockMsForTests = () => ms;
    UiSounds.SetRandomForTests(new Random(123), new Random(456));
    var events = new List<UiSoundEvent>();
    UiSounds.OnEventForTests = events.Add;
    UiSounds.Load(dir);
    Check(UiSounds.TotalCueCount == 37 && UiSounds.VerifiedCC0Count == 37 && UiSounds.LoadedCueCount == 37, "37 bundled PCM WAV hashes and CC0 manifest match");
    Check(!UiSounds.Enabled && !UiSounds.Muted && UiSounds.TabNavigationEnabled && Math.Abs(UiSounds.PitchVariationPercent-3) < .001, "off by default, soft navigation available, 3% pitch");
    Check(!UiSounds.IsCategoryEnabled(UiSoundCategory.Typing), "typing opt-in");
    UiSounds.Preview(UiSoundCue.Confirm,false);
    Check(events.Count == 0, "master disabled is silent");
    UiSounds.SetEnabled(true);
    UiSounds.PlayTabNavigation();
    var soft = events.Last();
    ms += 200;
    UiSoundNavigation.PlayChapter("Spell Quests");
    var themed = events.Last();
    Check(soft.Cue == UiSoundCue.Navigate && themed.Cue == UiSoundCue.Spellbook && soft.EffectiveGain < themed.EffectiveGain, "soft group navigation and themed chapter");
    string[] pages = ["Gear","Spells","Monstrology","Collect Spells","Unlearn Spells","Spell Quests","Items","Quests","My Quests","Quest Tree","Quest Editor","Furniture","Recipes","Vendors","Shops and Codes","Badges","Locations","Teleport Rooms","Bosses","Best Gear","Pet Talents","Pet Derby"];
    UiSoundCue[] expected = [UiSoundCue.Gear,UiSoundCue.SpellCard,UiSoundCue.TreasureCard,UiSoundCue.Spellbook,UiSoundCue.Spellbook,UiSoundCue.Spellbook,UiSoundCue.Inventory,UiSoundCue.QuestLog,UiSoundCue.QuestLog,UiSoundCue.QuestLog,UiSoundCue.QuestLog,UiSoundCue.Furniture,UiSoundCue.Crafting,UiSoundCue.Vendor,UiSoundCue.Vendor,UiSoundCue.Badge,UiSoundCue.WorldMap,UiSoundCue.MapTransition,UiSoundCue.RareItemInspect,UiSoundCue.RareItemInspect,UiSoundCue.Pet,UiSoundCue.Pet];
    Check(pages.Select(UiSoundNavigation.ChapterCue).SequenceEqual(expected), "22 chapter cue identities");
    UiSounds.SetTabNavigationEnabled(false);
    var prev = events.Count; UiSounds.PlayTabNavigation();
    Check(events.Count == prev, "soft-navigation opt-out");
    var seen = new HashSet<UiSoundCue>();
    UiSoundCue? last = null;
    for (int i=0;i<64;i++) {var current=UiSounds.SelectFurnitureVariant(); if(current==null || current==last) throw new Exception("furniture repeats"); seen.Add(current.Value);last=current;}
    Check(seen.Count==4,"furniture has four non-repeating samples");
    UiSounds.Mixer.ClearAllImmediate();
    UiSounds.Preview(UiSoundCue.Confirm,false);
    Check(events.Last().PitchFactor==1.0,"original preview exact rate");
    for(int i=0;i<10;i++) UiSounds.Preview(UiSoundCue.Gear,true);
    Check(events.Last().PitchFactor is >= 0.97 and <= 1.03 && events.Last().PitchFactor != 1 && UiSounds.Mixer.ActiveVoiceCount==6, "random pitch bounded and six-voice cap");
    short[] pcm = new short[960*2];
    UiSounds.Mixer.RenderFramesArray(pcm,960);
    Check(pcm.Any(v=>v!=0) && pcm.All(v=>v>short.MinValue && v<short.MaxValue),"mixed PCM nonzero and no hard clipping");
    var sample = Enumerable.Repeat(.2f, 4800).ToArray();
    var mixer = new PolyphonicAudioMixer();
    void Trigger(PolyphonicAudioMixer mix, UiSoundCue cue, double gain=1) => mix.Trigger(cue,UiSoundCategory.NavigationUi,2,sample,48000,1,gain,1);
    Trigger(mixer,UiSoundCue.Gear); mixer.RenderFramesArray(pcm,960);var solo=pcm[1000];
    Trigger(mixer,UiSoundCue.Confirm);mixer.RenderFramesArray(pcm,960);var duo=pcm[1000];
    Check(duo>solo && solo>0,"audible signals overlap without serialization");
    UiSounds.SetMuted(true);
    Check(!UiSounds.Mixer.HasActiveAudio,"mute immediately clears software voices");
    UiSounds.SetMuted(false);
    UiSounds.SetCategoryEnabled(UiSoundCategory.WizardThemed,false);
    prev=events.Count; ms+=500; UiSoundNavigation.PlayChapter("Gear");
    Check(events.Count==prev,"category mute");
    UiSounds.SetCategoryEnabled(UiSoundCategory.WizardThemed,true);
    UiSounds.Save(dir); UiSounds.Load(dir);
    Check(UiSounds.Enabled && !UiSounds.TabNavigationEnabled,"settings persist independently");
    UiSounds.Mixer.ClearAllImmediate();

    var check = new CheckBox { Content="Switch", Width=130,Height=44,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    var win = new Window {Width=400,Height=240,Content=new Panel{Children={check}}};
    using var coordinator = new AudioInteractionCoordinator(win);
    win.Show(); Dispatcher.UIThread.RunJobs(); win.CaptureRenderedFrame()?.Dispose();
    var feedback=coordinator.ToggleFeedbackCount;
    check.IsChecked=true; Dispatcher.UIThread.RunJobs();
    Check(coordinator.ToggleFeedbackCount==feedback,"programmatic toggle silent");
    check.IsChecked=false; Dispatcher.UIThread.RunJobs();
    ms+=500; win.MouseDown(new Point(15,22),MouseButton.Left);win.MouseUp(new Point(15,22),MouseButton.Left);Dispatcher.UIThread.RunJobs();
    Check(check.IsChecked==true && coordinator.ToggleFeedbackCount==feedback+1 && events.Last().Cue==UiSoundCue.SwitchOn,"real pointer switch on exactly once");
    ms+=500;check.Focus();win.KeyPressQwerty(PhysicalKey.Space,RawInputModifiers.None);win.KeyReleaseQwerty(PhysicalKey.Space,RawInputModifiers.None);Dispatcher.UIThread.RunJobs();
    Check(check.IsChecked==false && coordinator.ToggleFeedbackCount==feedback+2 && events.Last().Cue==UiSoundCue.SwitchOff,"real Space switch off exactly once");
    AudioInteraction.SetAsyncCommit(check,true);long generation=0;
    check.IsCheckedChanged += (_,_)=> generation=AudioInteraction.BeginAsyncToggle(check);
    ms+=500; win.MouseDown(new Point(15,22),MouseButton.Left);win.MouseUp(new Point(15,22),MouseButton.Left);Dispatcher.UIThread.RunJobs();
    Check(generation>0 && coordinator.ToggleFeedbackCount==feedback+2,"async switch stays silent pending commit");
    var pending=generation;
    AudioInteraction.CompleteAsyncToggle(check,pending,false,false);
    Check(coordinator.ToggleFeedbackCount==feedback+2 && check.IsChecked==true,"async rejection emits no successful cue and audio does not rewrite UI");
    check.IsChecked=false;Dispatcher.UIThread.RunJobs();
    ms+=500;win.MouseDown(new Point(15,22),MouseButton.Left);win.MouseUp(new Point(15,22),MouseButton.Left);Dispatcher.UIThread.RunJobs();
    AudioInteraction.CompleteAsyncToggle(check,generation,true,true);
    Check(coordinator.ToggleFeedbackCount==feedback+3,"async success emits after acceptance");
    // Two overlapping real pointer generations; stale completion must not emit.
    check.IsChecked=false;Dispatcher.UIThread.RunJobs();
    ms+=500;win.MouseDown(new Point(15,22),MouseButton.Left);win.MouseUp(new Point(15,22),MouseButton.Left);Dispatcher.UIThread.RunJobs();
    var older=generation;
    ms+=500;win.MouseDown(new Point(15,22),MouseButton.Left);win.MouseUp(new Point(15,22),MouseButton.Left);Dispatcher.UIThread.RunJobs();
    var newer=generation; var beforeStale=coordinator.ToggleFeedbackCount;
    AudioInteraction.CompleteAsyncToggle(check,older,true,true);
    Check(older!=newer && coordinator.StaleAsyncIgnoredCount>0 && coordinator.ToggleFeedbackCount==beforeStale,"stale async completion ignored");
    AudioInteraction.CompleteAsyncToggle(check,newer,true,false);
    win.Close();

    foreach (var width in new[]{240,480,880}) {
        var row=AudioSettingsLayout.Row("Cue previewer",new ComboBox{MaxWidth=480,MinWidth=0},"Audition a selected sample at original rate.",Avalonia.Media.Brushes.Gray);
        var layoutWindow=new Window{Width=width,Height=180,Content=row};
        layoutWindow.Show();Dispatcher.UIThread.RunJobs();layoutWindow.CaptureRenderedFrame()?.Dispose();
        var title=(TextBlock)row.Children[0];
        Check(title.Bounds.Width>=width-24 && title.Bounds.Height<60,"preview title receives independent full width "+width);
        layoutWindow.Close();
    }

    Check(WaveOutAudioSink.BUFFER_COUNT==4 && WaveOutAudioSink.BUFFER_FRAMES==960 && WaveOutAudioSink.QUEUED_DEPTH_MS==80,"4 x 20ms = 80ms queue");
    var closeCalls=0;var openCalls=0;
    var native=WaveOutAudioSink.CreateDelegateNative(()=>{Interlocked.Increment(ref openCalls);return 0;},_=>0,_=>0,_=>0,()=>0,()=>{Interlocked.Increment(ref closeCalls);return 1;},()=>WaveOutAudioSink.WHDR_DONE);
    mixer=new PolyphonicAudioMixer();var sink=new WaveOutAudioSink(mixer,native,20,1000);
    Trigger(mixer,UiSoundCue.Gear);sink.NotifyAudioActive();Until(()=>sink.IsQuarantined,"permanent close failure");
    Trigger(mixer,UiSoundCue.Gear);sink.NotifyAudioActive();Thread.Sleep(60);
    Check(openCalls==1 && closeCalls==1 && sink.IsQuarantined && sink.CloseErrorCount==1,"failure quarantines device and prevents reopen");
    sink.Dispose();Check(!sink.HandlesDisposed,"driver callback event preserved on permanent close failure");
    mixer=new PolyphonicAudioMixer();
    var stillPlaying=WaveOutAudioSink.CreateDelegateNative(()=>0,_=>0,_=>0,_=>WaveOutAudioSink.WAVERR_STILLPLAYING,()=>0,()=>WaveOutAudioSink.WAVERR_STILLPLAYING,()=>WaveOutAudioSink.WHDR_DONE);
    var stuck=new WaveOutAudioSink(mixer,stillPlaying,20,1000);
    Trigger(mixer,UiSoundCue.Gear);stuck.NotifyAudioActive();Until(()=>stuck.IsQuarantined,"still playing close failure");
    stuck.Dispose();Check(stuck.LeakedBuffersOnDriverOwnershipCount==4 && stuck.DisposedBuffersCount==0 && !stuck.HandlesDisposed,"unreleased driver-owned buffers and callback retained");
    mixer=new PolyphonicAudioMixer();
    var prepFailure=WaveOutAudioSink.CreateDelegateNative(()=>0,_=>1,_=>0,_=>0,()=>0,()=>0,()=>WaveOutAudioSink.WHDR_DONE);
    var failedPrepare=new WaveOutAudioSink(mixer,prepFailure,20,1000);
    Trigger(mixer,UiSoundCue.Gear);failedPrepare.NotifyAudioActive();Until(()=>failedPrepare.PrepareErrorCount>0,"prepare failure");
    failedPrepare.Dispose();Check(failedPrepare.DisposedBuffersCount==1 && failedPrepare.HandlesDisposed,"failed prepare releases non-driver-owned resources");
    using var gate=new ManualResetEventSlim(false);
    using var entered=new ManualResetEventSlim(false);
    var native2=WaveOutAudioSink.CreateDelegateNative(()=>0,_=>0,_=>0,_=>0,()=>0,()=>{entered.Set();gate.Wait();return 0;},()=>WaveOutAudioSink.WHDR_DONE);
    mixer=new PolyphonicAudioMixer();var sink2=new WaveOutAudioSink(mixer,native2,20,30);
    Trigger(mixer,UiSoundCue.Gear);sink2.NotifyAudioActive();Until(()=>entered.IsSet,"blocked close");
    sink2.Dispose(); Check(sink2.ThreadJoinTimedOut && !sink2.HandlesDisposed,"thread timeout retains callback handles");
    gate.Set();Thread.Sleep(60);
    UiSounds.Shutdown();
    Console.WriteLine("Manager audio-only checks complete. No hardware audio or desktop windows opened.");
}
finally {
    Directory.Delete(dir,true);
}
class VerifyApp:Application { public override void Initialize() => Styles.Add(new FluentTheme()); }
