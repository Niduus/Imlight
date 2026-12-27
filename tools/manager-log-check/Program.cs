using System.Reflection;
using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
AppBuilder.Configure<TestApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
var asm=Assembly.Load("ImlightManager");
Type T(string n)=>asm.GetType("Imlight.Setup."+n,true)!;
object New(string n,params object[] a)=>Activator.CreateInstance(T(n),flags,null,a,null)!;
// Never show the real manager: its Opened handlers start services and check for updates.
var root=Path.Combine(Path.GetTempPath(),"imlight-log-check-"+Guid.NewGuid().ToString("N"));
try {
Directory.CreateDirectory(Path.Combine(root,"Server","Config")); Directory.CreateDirectory(Path.Combine(root,"Server","logs"));
File.WriteAllText(Path.Combine(root,"Server","Config","Imlight.ini"),"[Global Settings]\nServerName=Synthetic\n");
var log=Path.Combine(root,"Server","logs","log20261226.txt");
File.WriteAllLines(log,Enumerable.Range(1,50).Select(i=>$"2026-12-26 22:20:00 [INF] Synthetic distinct row {i}"));
var manager=New("ServerManager",root);var w=(Window)New("ManagerWindow",manager);
object F(string n)=>w.GetType().GetField(n,flags)!.GetValue(w)!;
void Call(string n,params object[] a)=>w.GetType().GetMethod(n,flags)!.Invoke(w,a);
w.GetType().GetField("_logTabShown",flags)!.SetValue(w,true);
void RefreshExpected(int count,string label){
    Call("RefreshLog");
    for(int i=0;i<200;i++){Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); if(!(bool)F("_logReading") && ((IList)F("_logRows")).Count==count)break;}
    if(((IList)F("_logRows")).Count!=count)throw new Exception(label+" expected "+count+" got "+((IList)F("_logRows")).Count);
    Console.WriteLine("PASS "+label+" count="+count);
}
RefreshExpected(50,"initial read");
var list=(ItemsControl)F("_logLines");var data=(IList)F("_logRows");
var text=(SelectableTextBlock)list.ItemTemplate!.Build(data[0])!;
if(string.IsNullOrWhiteSpace(text.Text) || text.Foreground is null)throw new Exception("empty template");Console.WriteLine("PASS actual log template text and brush on UI thread");
File.AppendAllLines(log,["2026-12-26 22:21:00 [WRN] Synthetic warning","2026-12-26 22:21:01 [ERR] Synthetic error","2026-12-26 22:21:02 [DBG] Synthetic debug","2026-12-26 22:21:03 [INF] Synthetic repeated","2026-12-26 22:21:04 [INF] Synthetic repeated"]);
RefreshExpected(53,"append, debug hidden, repetitions folded");
((ComboBox)F("_logLevel")).SelectedIndex=1;RefreshExpected(1,"errors");
((ComboBox)F("_logLevel")).SelectedIndex=2;RefreshExpected(1,"warnings");
((ComboBox)F("_logLevel")).SelectedIndex=5;RefreshExpected(1,"debug override");
((ComboBox)F("_logLevel")).SelectedIndex=0;((CheckBox)F("_hideDebug")).IsChecked=false;RefreshExpected(54,"all levels");
((TextBox)F("_logSearch")).Text="synthetic warning";RefreshExpected(1,"search");
((TextBox)F("_logSearch")).Text="";((CheckBox)F("_logRepeated")).IsChecked=true;RefreshExpected(1,"repeated");
((CheckBox)F("_logRepeated")).IsChecked=false;RefreshExpected(54,"clear");
((CheckBox)F("_pauseLog")).IsChecked=true;File.AppendAllLines(log,["2026-12-26 22:21:05 [INF] Synthetic pause"]);Call("RefreshLog");Dispatcher.UIThread.RunJobs();if(((IList)F("_logRows")).Count!=54)throw new Exception("pause changed rows");Console.WriteLine("PASS pause");
((CheckBox)F("_pauseLog")).IsChecked=false;RefreshExpected(55,"resume");
} finally { if(Directory.Exists(root)) Directory.Delete(root,recursive:true); }
class TestApp:Application{public override void Initialize(){Styles.Add(new FluentTheme());RequestedThemeVariant=ThemeVariant.Dark;}}
