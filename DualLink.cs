using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Xml.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

public class SavedSetting {
 public string Name; public bool Exists; public RegistryValueKind Kind;
 [XmlElement("Text",typeof(string)), XmlElement("Number",typeof(int)), XmlElement("LargeNumber",typeof(long)), XmlElement("Bytes",typeof(byte[])), XmlElement("Strings",typeof(string[]))]
 public object Value;
}
public class SavedSteamFile { public bool Exists; public byte[] Data; }

// Setup changes only these app settings. Backups stay on the receiving PC, never beside the portable EXE.
public static class PcSetup {
 public const string IdmKey="Software\\DownloadManager";
 public static readonly string IdmBackup=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DualLink","idm-before-setup.xml");
 public const string SteamSettings="\"proxyconfig\"\r\n{\r\n\t\"proxy_mode\"\t\t\"2\"\r\n\t\"address\"\t\t\"http://127.0.0.1\"\r\n\t\"port\"\t\t\"17891\"\r\n\t\"exclude_local\"\t\t\"1\"\r\n}\r\n";
 public static readonly Dictionary<string,object> IdmSettings=new Dictionary<string,object> {
  {"HttpProxy","127.0.0.1"},{"HttpPort","17891"},{"HttpsProxy","127.0.0.1"},{"HttpsPort","17891"},
  {"UseHttpProxy",1},{"UseHttpsProxy",1},{"UseFtpProxy",0},{"bUseSocks",0},{"nProxyMode",16},
  {"ExceptionProxyServers",""},{"MaxConnectionsNumber",32}
 };
 static string RegistryText(RegistryKey root,string path,string name) {
  using(var key=root.OpenSubKey(path)) return key==null?null:key.GetValue(name) as string;
 }
 static string ExistingExe(IEnumerable<string> paths) {
  foreach(var path in paths) if(!string.IsNullOrWhiteSpace(path)) {
   var p=Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
   if(File.Exists(p)) return Path.GetFullPath(p);
  }
  return null;
 }
 public static string FindIdm() {
  return ExistingExe(new[]{RegistryText(Registry.CurrentUser,IdmKey,"ExePath"),
   RegistryText(Registry.LocalMachine,"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\IDMan.exe",""),
   RegistryText(Registry.LocalMachine,"SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Internet Download Manager","DisplayIcon"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Internet Download Manager","IDMan.exe"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Internet Download Manager","IDMan.exe")});
 }
 public static string FindSteam() {
  var paths=new[]{RegistryText(Registry.CurrentUser,"Software\\Valve\\Steam","SteamExe"),
   SteamExe(RegistryText(Registry.CurrentUser,"Software\\Valve\\Steam","SteamPath")),
   SteamExe(RegistryText(Registry.LocalMachine,"SOFTWARE\\WOW6432Node\\Valve\\Steam","InstallPath")),
   SteamExe(RegistryText(Registry.LocalMachine,"SOFTWARE\\Valve\\Steam","InstallPath")),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam","steam.exe")};
  var exe=ExistingExe(paths); return exe==null?null:Path.GetDirectoryName(exe);
 }
 static string SteamExe(string directory) { return string.IsNullOrWhiteSpace(directory)?null:Path.Combine(directory,"steam.exe"); }
 public static bool Running(string name) {
  var processes=Process.GetProcessesByName(name); bool found=processes.Length>0;
  foreach(var process in processes) process.Dispose(); return found;
 }
 public static void RequireClosed(string name) {
  if(Running(name)) throw new IOException("Exit "+(name=="IDMan"?"IDM (including its icon near the Windows clock)":"Steam")+" first, then try again. Your downloads have not been stopped.");
 }
 public static string SteamConfig(string directory) { return Path.Combine(directory,"config","proxyconfig.vdf"); }
 public static string SteamBackup(string directory) { return Path.Combine(directory,"config","proxyconfig.duallink-backup.xml"); }
 public static void AtomicWrite(string path,byte[] bytes) {
  Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
  string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try {
   using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { stream.Write(bytes,0,bytes.Length); stream.Flush(true); }
   if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
  } finally { if(File.Exists(temp)) File.Delete(temp); }
 }
 public static void Save<T>(string path,T data) {
  using(var stream=new MemoryStream()) { new XmlSerializer(typeof(T)).Serialize(stream,data); AtomicWrite(path,stream.ToArray()); }
 }
 public static T Load<T>(string path) {
  var settings=new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null};
  using(var reader=System.Xml.XmlReader.Create(path,settings)) return (T)new XmlSerializer(typeof(T)).Deserialize(reader);
 }
 static SavedSetting[] Snapshot(RegistryKey key) {
  return IdmSettings.Keys.Select(name=>{
   bool exists=key.GetValueNames().Contains(name,StringComparer.OrdinalIgnoreCase);
   return new SavedSetting{Name=name,Exists=exists,Kind=exists?key.GetValueKind(name):RegistryValueKind.String,
    Value=exists?key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames):null};
  }).ToArray();
 }
 static SavedSetting[] ReadIdmBackup(string path) {
  var saved=Load<SavedSetting[]>(path);
  if(saved==null || saved.Length!=IdmSettings.Count || saved.Any(x=>x==null || !IdmSettings.ContainsKey(x.Name)) || saved.Select(x=>x.Name).Distinct().Count()!=saved.Length)
   throw new IOException("The IDM settings backup is invalid. No settings were changed.");
  return saved;
 }
 static void PutBack(RegistryKey key,SavedSetting[] saved) {
  foreach(var item in saved) if(item.Exists) key.SetValue(item.Name,item.Value,item.Kind); else key.DeleteValue(item.Name,false);
  key.Flush();
 }
 public static bool IdmReady(RegistryKey key) {
  return key!=null && IdmSettings.All(pair=>object.Equals(key.GetValue(pair.Key,null,RegistryValueOptions.DoNotExpandEnvironmentNames),pair.Value)
   && key.GetValueKind(pair.Key)==(pair.Value is int?RegistryValueKind.DWord:RegistryValueKind.String));
 }
 public static bool IdmReady() { using(var key=Registry.CurrentUser.OpenSubKey(IdmKey)) return IdmReady(key); }
 // The test harness passes an isolated registry key and directory to exercise the actual setup/restore code.
 public static string ChangeIdm(RegistryKey key,string backup,bool restore) {
  if(restore && !File.Exists(backup)) return "IDM: no saved settings to restore.";
  var before=Snapshot(key);
  if(!restore && IdmReady(key)) return "IDM: already using DualLink.";
  SavedSetting[] saved=null;
  if(File.Exists(backup)) saved=ReadIdmBackup(backup);
  if(restore) {
   // Keep later manual edits: only revert values that still match our setup or the original backup.
   foreach(var item in before) {
    var original=saved.Single(x=>x.Name==item.Name);
    bool unchanged=item.Exists && object.Equals(item.Value,IdmSettings[item.Name]) && item.Kind==(IdmSettings[item.Name] is int?RegistryValueKind.DWord:RegistryValueKind.String);
    bool originalValue=item.Exists==original.Exists && (!item.Exists || (item.Kind==original.Kind && EqualValue(item.Value,original.Value)));
    if(!unchanged && !originalValue) throw new IOException("IDM settings were edited after setup. Restore was stopped to preserve those edits. Your backup is at "+backup);
   }
  } else if(saved==null) Save(backup,before);
  try {
   if(restore) PutBack(key,saved);
   else { foreach(var pair in IdmSettings) key.SetValue(pair.Key,pair.Value,pair.Value is int?RegistryValueKind.DWord:RegistryValueKind.String); key.Flush(); if(!IdmReady(key)) throw new IOException("IDM settings could not be verified."); }
  } catch(Exception error) {
   try { PutBack(key,before); } catch(Exception rollback) { throw new IOException(error.Message+" Previous settings could not be put back: "+rollback.Message+". Backup: "+backup,error); }
   throw;
  }
  if(restore) File.Delete(backup);
  return restore?"IDM: previous settings restored.":"IDM: setup complete. Open IDM to use DualLink.";
 }
 static bool EqualValue(object a,object b) {
  if(a is byte[] && b is byte[]) return ((byte[])a).SequenceEqual((byte[])b);
  if(a is string[] && b is string[]) return ((string[])a).SequenceEqual((string[])b);
  return object.Equals(a,b);
 }
 public static bool SteamReady(string directory) {
  string path=SteamConfig(directory); return File.Exists(path) && IsSteamSettings(File.ReadAllBytes(path));
 }
 static bool IsSteamSettings(byte[] bytes) {
  string value; using(var reader=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true)) value=reader.ReadToEnd();
  // Compare quoted tokens, allowing Steam to reorder fields or reformat whitespace, but not unknown settings.
  var match=Regex.Match(value,"^\\s*\"proxyconfig\"\\s*\\{(?<body>[^{}]*)\\}\\s*$"); if(!match.Success) return false;
  string body=match.Groups["body"].Value; const string pair="\"(?<key>[^\"\\\\]*)\"\\s*\"(?<value>[^\"\\\\]*)\"";
  if(!string.IsNullOrWhiteSpace(Regex.Replace(body,pair,""))) return false;
  var pairs=Regex.Matches(body,pair).Cast<Match>().ToArray();
  var expected=new Dictionary<string,string>{{"proxy_mode","2"},{"address","http://127.0.0.1"},{"port","17891"},{"exclude_local","1"}};
  return pairs.Length==4 && pairs.Select(p=>p.Groups["key"].Value).Distinct().Count()==4 && pairs.All(p=>expected.ContainsKey(p.Groups["key"].Value) && expected[p.Groups["key"].Value]==p.Groups["value"].Value);
 }
 public static string ChangeSteam(string directory,bool restore) {
  string config=SteamConfig(directory),backup=SteamBackup(directory);
  var before=new SavedSteamFile{Exists=File.Exists(config)}; if(before.Exists) before.Data=File.ReadAllBytes(config);
  if(restore && !File.Exists(backup)) return "Steam: no saved settings to restore.";
  if(!restore && before.Exists && IsSteamSettings(before.Data)) return "Steam: already using DualLink.";
  SavedSteamFile saved=null; if(File.Exists(backup)) {
   saved=Load<SavedSteamFile>(backup);
   if(saved==null || (saved.Exists && saved.Data==null)) throw new IOException("The Steam backup is invalid. No settings were changed.");
  }
  if(restore) {
   bool original=before.Exists==saved.Exists && (!before.Exists || before.Data.SequenceEqual(saved.Data));
   if(!original && (!before.Exists || !IsSteamSettings(before.Data))) throw new IOException("Steam proxy settings were edited after setup. Restore was stopped to preserve those edits. Your backup is at "+backup);
   if(saved.Exists) AtomicWrite(config,saved.Data); else if(before.Exists) File.Delete(config);
   File.Delete(backup);
  } else {
   if(saved==null) Save(backup,before);
   AtomicWrite(config,Encoding.UTF8.GetBytes(SteamSettings));
   if(!SteamReady(directory)) throw new IOException("Steam settings could not be verified. Previous settings are saved at "+backup);
  }
  return restore?"Steam: previous settings restored.":"Steam: setup complete. Open Steam to use DualLink.";
 }
 public static string ConfigureIdm(bool restore) {
  if(!restore && IdmReady()) return "IDM: already using DualLink.";
  RequireClosed("IDMan");
  using(var key=Registry.CurrentUser.CreateSubKey(IdmKey)) return ChangeIdm(key,IdmBackup,restore);
 }
 public static async Task<string> ConfigureSteam(string directory,bool restore) {
  if(!restore && SteamReady(directory)) return "Steam: already using DualLink.";
  RequireClosed("steam");
  try { return ChangeSteam(directory,restore); }
  catch(UnauthorizedAccessException) { }
  // Elevate only the Steam file operation. IDM always uses the original user's HKCU, even with different UAC credentials.
  var start=new ProcessStartInfo(Application.ExecutablePath,(restore?"--restore-steam ":"--setup-steam ")+"\""+directory+"\"") { UseShellExecute=true,Verb="runas" };
  using(var process=Process.Start(start)) {
   await Task.Run(()=>process.WaitForExit());
   if(process.ExitCode!=0) throw new IOException("Steam setup did not finish. If Windows declined permission, allow the administrator request and try again.");
  }
  return restore?"Steam: previous settings restored.":"Steam: setup complete. Open Steam to use DualLink.";
 }
 public static int SteamHelper(string directory,bool restore) {
  try {
   string full=Path.GetFullPath(directory);
   if(!File.Exists(Path.Combine(full,"steam.exe"))) throw new IOException("Steam was not found in the selected installation folder.");
   RequireClosed("steam"); ChangeSteam(full,restore); return 0;
  } catch(Exception error) { MessageBox.Show(error.Message,"DualLink setup",MessageBoxButtons.OK,MessageBoxIcon.Error); return 1; }
 }
}

public class Link {
 public string Name; public int Index; public IPAddress Address; public long Bytes, Previous; public int Active;
 public string Id { get { return Index+"/"+Address; } }
 public override string ToString() { return Name+"  ("+Address+")"; }
 public static Link[] Discover() {
  var result=new List<Link>();
  foreach(var n in NetworkInterface.GetAllNetworkInterfaces()) try {
   if(n.OperationalStatus!=OperationalStatus.Up || (n.NetworkInterfaceType!=NetworkInterfaceType.Ethernet && n.NetworkInterfaceType!=NetworkInterfaceType.Wireless80211)) continue;
   var p=n.GetIPProperties(); var a=p.UnicastAddresses.FirstOrDefault(x=>x.Address.AddressFamily==AddressFamily.InterNetwork);
   if(a!=null && p.GatewayAddresses.Any()) result.Add(new Link{Name=n.Name, Index=p.GetIPv4Properties().Index, Address=a.Address});
  } catch(NetworkInformationException) {}
  return result.ToArray();
 }
}
// One socket and its receive buffer. Reading ahead makes a header cost about one read instead of one per byte; anything after the header stays buffered for the next step.
public sealed class Wire:IDisposable {
 const int MaxHeader=32768;
 static readonly Encoding Latin1=Encoding.GetEncoding(28591); // Maps every byte to one character and back, so unusual header bytes survive.
 public readonly TcpClient Client; public readonly NetworkStream Stream; public readonly byte[] Data=new byte[65536];
 public int Start,End,IdleSince; public bool Replied;
 public Wire(TcpClient client) { Client=client; client.NoDelay=true; Stream=client.GetStream(); }
 public int Count { get { return End-Start; } }
 public async Task<int> Fill() { Start=End=0; End=await Stream.ReadAsync(Data,0,Data.Length); return End; }
 public Task Send(string text) { var b=Latin1.GetBytes(text); return Stream.WriteAsync(b,0,b.Length); }
 // Returns the header block including its blank line, or null when the peer closed first or the block is too large. Unused bytes stay in Data.
 public async Task<string> Header() {
  if(Start>0) { Buffer.BlockCopy(Data,Start,Data,0,Count); End-=Start; Start=0; }
  int scan=0; bool blank=false;
  while(true) {
   for(;scan<End;scan++) {
    if(Data[scan]=='\n') { if(blank) { Start=scan+1; return Latin1.GetString(Data,0,Start); } blank=true; }
    else if(Data[scan]!='\r') blank=false;
   }
   if(End>=MaxHeader) return null;
   int n=await Stream.ReadAsync(Data,End,Data.Length-End); if(n==0) return null; End+=n;
  }
 }
 // A waiting connection should be silent. Readable means that the server closed it or sent something unexpected.
 public bool Quiet() { try { return Count==0 && !Client.Client.Poll(0,SelectMode.SelectRead); } catch(Exception) { return false; } }
 public void Dispose() { Client.Close(); }
}
// The part of an HTTP response needed to know where it ends, so that both connections can be used again afterwards.
public class Reply {
 public string Head; public int Status; public bool Chunked,KeepServer,KeepClient; public long Length=-1; // Length<0: ends when the server closes.
 // Returns null for anything that is not an ordinary HTTP/1.x response; the caller then passes it through unchanged.
 public static Reply Parse(string header,bool head,bool keepClient) {
  var lines=header.Split('\n'); var status=lines[0].TrimEnd('\r').Split(' '); var reply=new Reply();
  if(!status[0].StartsWith("HTTP/1.",StringComparison.Ordinal) || status.Length<2 || !int.TryParse(status[1],out reply.Status)) return null;
  var text=new StringBuilder(header.Length+32).Append(lines[0].TrimEnd('\r')).Append("\r\n");
  bool close=status[0]=="HTTP/1.0",skip=false,encoded=false,conflict=false;
  for(int i=1;i<lines.Length;i++) {
   string line=lines[i].TrimEnd('\r'); if(line.Length==0) continue;
   if(line[0]==' ' || line[0]=='\t') { if(!skip) text.Append(line).Append("\r\n"); continue; }
   int colon=line.IndexOf(':'); string key=(colon<0?line:line.Substring(0,colon)).Trim().ToLowerInvariant(),value=colon<0?"":line.Substring(colon+1).Trim();
   skip=key=="connection" || key=="proxy-connection" || key=="keep-alive";
   if(skip) { if(key=="connection") { if(Has(value,"close")) close=true; else if(Has(value,"keep-alive")) close=false; } continue; }
   if(key=="transfer-encoding") { encoded=true; reply.Chunked=value.EndsWith("chunked",StringComparison.OrdinalIgnoreCase); }
   else if(key=="content-length") { long n; if(!long.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out n) || (reply.Length>=0 && reply.Length!=n)) conflict=true; else reply.Length=n; }
   text.Append(line).Append("\r\n");
  }
  if(head || reply.Status==204 || reply.Status==304) { reply.Length=0; reply.Chunked=false; }
  else if(encoded || conflict) { reply.Length=-1; if(conflict) reply.Chunked=false; }
  bool ends=reply.Chunked || reply.Length>=0; reply.KeepServer=ends && !close; reply.KeepClient=ends && keepClient;
  reply.Head=text.Append(reply.KeepClient?"Connection: keep-alive\r\n\r\n":"Connection: close\r\n\r\n").ToString(); return reply;
 }
 public static bool Has(string value,string token) { return value.IndexOf(token,StringComparison.OrdinalIgnoreCase)>=0; }
}
// Follows chunked framing to find the end of the body. The bytes themselves pass through unchanged.
public class Chunks {
 public bool Done; long size; bool digits; int state; // 0 size, 1 rest of size line, 2 data, 3 end of data, 4 trailer line start, 5 rest of trailer line
 public int Take(byte[] data,int start,int count) {
  int i=start,end=start+count;
  while(i<end && !Done) {
   if(state==2) { int n=(int)Math.Min(size,end-i); i+=n; size-=n; if(size==0) state=3; continue; }
   int c=data[i++];
   if(state<=1) {
    int digit=state==1?-1:c>='0'&&c<='9'?c-'0':(c|32)>='a'&&(c|32)<='f'?(c|32)-'a'+10:-1;
    if(digit>=0) { if(size>long.MaxValue>>4) throw new IOException("Invalid chunk size"); size=size*16+digit; digits=true; continue; }
    if(!digits) throw new IOException("Invalid chunk size");
    state=1; if(c=='\n') { state=size==0?4:2; digits=false; }
   } else if(state==3) { if(c=='\n') state=0; else if(c!='\r') throw new IOException("Invalid chunk ending"); }
   else if(state==4) { if(c=='\n') Done=true; else if(c!='\r') state=5; }
   else if(c=='\n') state=4;
  }
  return i-start;
 }
}
public class Proxy {
 const int DialMs=6000,NextAddressMs=500,NextLinkMs=1500,AvoidMs=30000,NamesMs=30000,IdleServerMs=15000,IdleClientMs=60000,MaxIdle=128;
 class Route:IDisposable { public Link Link; public string Key; public Wire Wire; public bool Reused; public void Dispose() { Wire.Dispose(); } }
 class Miss { public int Count,Since; }
 class Name { public Task<IPAddress[]> Addresses; public int Since; }
 static readonly Dictionary<string,Name> names=new Dictionary<string,Name>(StringComparer.OrdinalIgnoreCase); static int rotate;
 public volatile Link[] Links; public Action<string> Log; public TcpListener Listener; public int[] Ports={80,443};
 int next; readonly SemaphoreSlim limit=new SemaphoreSlim(512); readonly CancellationTokenSource stop=new CancellationTokenSource(); System.Threading.Timer sweeper;
 readonly Dictionary<string,List<Wire>> idle=new Dictionary<string,List<Wire>>(); int idleCount;
 readonly Dictionary<string,Miss> misses=new Dictionary<string,Miss>();
 public Proxy(Link[] links,Action<string> log) { Links=links; Log=log; }
 // Task.Run matters: started directly from the window, every network step of every download would queue on the window's single UI thread.
 public void Start(int port=17891) { Listener=new TcpListener(IPAddress.Loopback,port); Listener.Start(); sweeper=new System.Threading.Timer(s=>Sweep(),null,5000,5000); Task.Run(()=>Accept()); }
 public void Stop() { stop.Cancel(); Listener.Stop(); if(sweeper!=null) sweeper.Dispose(); Sweep(); }
 async Task Accept() {
  while(!stop.IsCancellationRequested) {
   TcpClient c=null; try { c=await Listener.AcceptTcpClientAsync(); } catch(Exception) { if(stop.IsCancellationRequested) return; }
   if(c==null) { await Task.Delay(50); continue; } // One aborted connection must not end the proxy.
   if(!limit.Wait(0)) { c.Close(); continue; }
   Forget(Handle(c));
  }
 }

 // --- Connecting ---
 static void Forget(Task task) { task.ContinueWith(t=>t.Exception,TaskContinuationOptions.OnlyOnFaulted); }
 static async Task<bool> Within(Task task,int ms) {
  using(var cancel=new CancellationTokenSource()) {
   bool done=await Task.WhenAny(task,Task.Delay(ms,cancel.Token))==task; cancel.Cancel();
   if(!done) Forget(task);
   return done;
  }
 }
 // Parallel download segments start together and share one lookup.
 static Task<IPAddress[]> Resolve(string host) {
  lock(names) {
   Name name; if(names.TryGetValue(host,out name) && !name.Addresses.IsFaulted && Environment.TickCount-name.Since<NamesMs) return name.Addresses;
   if(names.Count>=1024) names.Clear();
   name=new Name{Addresses=Dns.GetHostAddressesAsync(host),Since=Environment.TickCount}; names[host]=name; return name.Addresses;
  }
 }
 // Starts the next attempt when the last one fails or takes longer than waitMs. The first success wins; late successes are closed.
 static async Task<T> Race<T>(IList<Func<Task<T>>> attempts,int waitMs) where T:class,IDisposable {
  var running=new List<Task<T>>(); int started=0; Exception last=null;
  while(true) {
   if(started<attempts.Count) running.Add(attempts[started++]());
   else if(running.Count==0) throw last;
   Task<T> done=null;
   if(started<attempts.Count) { var any=Task.WhenAny(running); if(await Within(any,waitMs)) done=any.Result; }
   else done=await Task.WhenAny(running);
   if(done==null) continue;
   running.Remove(done);
   if(done.Status==TaskStatus.RanToCompletion) {
    foreach(var late in running) Forget(late.ContinueWith(t=>{ if(t.Exception==null && !t.IsCanceled) t.Result.Dispose(); }));
    return done.Result;
   }
   last=done.Exception==null?new IOException("Connection cancelled"):done.Exception.GetBaseException();
  }
 }
 static async Task<TcpClient> Dial(Link link,IPAddress ip,int port) {
  var c=new TcpClient(AddressFamily.InterNetwork);
  try {
   if(link.Index!=0) c.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(link.Index));
   c.Client.Bind(new IPEndPoint(link.Address,0)); c.NoDelay=true;
   var t=c.ConnectAsync(ip,port); if(!await Within(t,DialMs)) throw new TimeoutException("Connection timed out"); await t; return c;
  } catch(Exception) { c.Close(); throw; }
 }
 public static async Task<TcpClient> Connect(Link link,string host,int port) {
  var addresses=(await Resolve(host)).Where(a=>a.AddressFamily==AddressFamily.InterNetwork).ToArray();
  if(addresses.Length==0) throw new IOException("No IPv4 address for destination");
  int first=(Interlocked.Increment(ref rotate)&int.MaxValue)%addresses.Length; // Spread connections over the server's addresses.
  var attempts=addresses.Select((a,i)=>(Func<Task<TcpClient>>)(()=>Dial(link,addresses[(first+i)%addresses.Length],port))).ToArray();
  try { return await Race(attempts,NextAddressMs); } catch(Exception) { lock(names) names.Remove(host); throw; }
 }
 // Fewest active connections first: a faster adapter finishes sooner and so receives more of the work. Ties take turns.
 // An adapter that failed for this host twice in a row goes last, except for one connection every AvoidMs that checks it again. Once is not enough: a single lost packet looks the same.
 Link[] Choose(string host) {
  lock(misses) {
   var choices=Links; if(choices.Length==0) throw new IOException("Select at least one adapter");
   int start=(next++&int.MaxValue)%choices.Length;
   var order=Enumerable.Range(0,choices.Length).Select(i=>choices[(start+i)%choices.Length]).OrderBy(l=>Avoided(l,host)).ThenBy(l=>Volatile.Read(ref l.Active)).ToArray();
   Miss miss; if(misses.TryGetValue(order[0].Id+"|"+host,out miss)) miss.Since=Environment.TickCount;
   Interlocked.Increment(ref order[0].Active); return order;
  }
 }
 bool Avoided(Link link,string host) { Miss miss; return misses.TryGetValue(link.Id+"|"+host,out miss) && miss.Count>1 && Environment.TickCount-miss.Since<AvoidMs; }
 async Task<Route> Open(string host,int port,bool reuse) {
  var order=Choose(host); Route route=null;
  try {
   var attempts=order.Select(link=>(Func<Task<Route>>)(async()=>{
    string key=link.Id+"|"+host+"|"+port; var wire=reuse?Take(key):null; bool reused=wire!=null;
    if(wire==null) wire=new Wire(await Connect(link,host,port)); return new Route{Link=link,Key=key,Wire=wire,Reused=reused};
   })).ToArray();
   try { route=await Race(attempts,NextLinkMs); }
   catch(Exception e) { Log(string.Join(", ",order.Select(l=>l.Name))+": connection failed ("+e.Message+")"); throw new IOException("No selected connection reached the destination"); }
   int winner=Array.IndexOf(order,route.Link);
   lock(misses) {
    foreach(var link in order.Take(winner)) { string key=link.Id+"|"+host; Miss miss; if(!misses.TryGetValue(key,out miss)) misses[key]=miss=new Miss(); miss.Count++; miss.Since=Environment.TickCount; }
    misses.Remove(route.Link.Id+"|"+host);
   }
   if(winner>0) { Interlocked.Increment(ref route.Link.Active); Log(string.Join(", ",order.Take(winner).Select(l=>l.Name))+": connection failed or was too slow; used "+route.Link.Name+" instead"); }
   return route;
  } finally { if(route==null || route.Link!=order[0]) Interlocked.Decrement(ref order[0].Active); }
 }
 void Close(Route route,bool reusable) { Interlocked.Decrement(ref route.Link.Active); if(!reusable || !Give(route.Key,route.Wire)) route.Dispose(); }

 // --- Idle server connections, kept briefly so that the next small request skips the lookup, handshake and slow start ---
 Wire Take(string key) {
  while(true) {
   Wire wire; lock(idle) { List<Wire> list; if(!idle.TryGetValue(key,out list)) return null; wire=list[list.Count-1]; list.RemoveAt(list.Count-1); idleCount--; if(list.Count==0) idle.Remove(key); }
   if(wire.Quiet()) return wire; wire.Dispose();
  }
 }
 bool Give(string key,Wire wire) {
  wire.IdleSince=Environment.TickCount;
  lock(idle) { if(stop.IsCancellationRequested || idleCount>=MaxIdle) return false; List<Wire> list; if(!idle.TryGetValue(key,out list)) idle[key]=list=new List<Wire>(); list.Add(wire); idleCount++; return true; }
 }
 void Sweep() {
  var old=new List<Wire>(); int now=Environment.TickCount; bool all=stop.IsCancellationRequested;
  lock(idle) {
   foreach(var key in idle.Keys.ToArray()) { idle[key].RemoveAll(w=>{ bool expired=all || now-w.IdleSince>=IdleServerMs; if(expired) old.Add(w); return expired; }); if(idle[key].Count==0) idle.Remove(key); }
   idleCount-=old.Count;
  }
  foreach(var wire in old) wire.Dispose();
  lock(misses) foreach(var key in misses.Where(p=>now-p.Value.Since>=AvoidMs*2).Select(p=>p.Key).ToArray()) misses.Remove(key);
 }

 // --- Serving one local client ---
 async Task Handle(TcpClient socket) {
  Wire client=null; Exception error=null;
  try {
   try { client=new Wire(socket); for(bool first=true;await Serve(client,first);first=false) {} } catch(Exception e) { error=e; }
   if(error!=null && !stop.IsCancellationRequested) Log(error.GetType().Name+": "+error.Message);
   if(error!=null && client!=null && !client.Replied) try { await client.Send("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); } catch(Exception) {}
  } finally { socket.Close(); limit.Release(); }
 }
 // Handles one request. Returns true if the client can send another on the same connection.
 async Task<bool> Serve(Wire client,bool first) {
  var reading=client.Header(); bool arrived=await Within(reading,first?15000:IdleClientMs);
  if(!first && (!arrived || reading.IsFaulted)) return false; // The app has finished with a kept-alive connection.
  if(!arrived) throw new TimeoutException("Header timeout");
  string header=await reading; if(header==null) { if(client.Count==0) return false; throw new IOException("Request headers incomplete or too large"); }
  client.Replied=false;
  var lines=header.TrimStart('\r','\n').Split('\n'); var start=lines[0].TrimEnd('\r').Split(' '); if(start.Length!=3) throw new IOException("Invalid request");
  bool tunnel=start[0]=="CONNECT"; Uri uri;
  if(!Uri.TryCreate(tunnel?"https://"+start[1]:start[1],UriKind.Absolute,out uri) || (uri.Scheme!="http" && uri.Scheme!="https") || uri.UserInfo.Length>0) throw new IOException("Invalid destination");
  if(!tunnel && start[0]!="GET" && start[0]!="HEAD") throw new IOException("Only HTTP downloads and HTTPS tunnels supported");
  if(!Ports.Contains(uri.Port)) throw new IOException("Only web ports 80 and 443 supported");
  if(tunnel) { await Tunnel(client,uri); return false; }
  bool keep=start[2]=="HTTP/1.1",skip=false; var request=new StringBuilder(header.Length+64).Append(start[0]).Append(' ').Append(uri.PathAndQuery).Append(" HTTP/1.1\r\n");
  foreach(var raw in lines.Skip(1)) {
   var line=raw.TrimEnd('\r'); if(line.Length==0) continue;
   if(line[0]==' ' || line[0]=='\t') { if(!skip) request.Append(line).Append("\r\n"); continue; }
   int colon=line.IndexOf(':'); string key=(colon<0?line:line.Substring(0,colon)).Trim().ToLowerInvariant(),value=colon<0?"":line.Substring(colon+1).Trim();
   if((key=="connection" || key=="proxy-connection") && Reply.Has(value,"close")) keep=false;
   if((key=="content-length" && value!="0") || key=="transfer-encoding") keep=false; // A body is not forwarded, so what follows cannot be read as a request.
   skip=key=="proxy-authorization" || key=="proxy-connection" || key=="connection" || key=="keep-alive" || key=="upgrade" || key=="host" || key=="content-length" || key=="transfer-encoding";
   if(!skip) request.Append(line).Append("\r\n");
  }
  return await Fetch(client,uri,start[0]=="HEAD",request.Append("Host: ").Append(uri.Authority).Append("\r\nConnection: keep-alive\r\n\r\n").ToString(),keep);
 }
 async Task Tunnel(Wire client,Uri uri) {
  var route=await Open(uri.DnsSafeHost,uri.Port,false);
  try {
   client.Replied=true; await client.Send("HTTP/1.1 200 Connection Established\r\n\r\n");
   var down=Pump(route.Wire,client,route.Link); var up=Pump(client,route.Wire,null); await Task.WhenAny(down,up);
   client.Dispose(); route.Dispose(); try { await Task.WhenAll(down,up); } catch(Exception) {}
  } finally { Close(route,false); }
 }
 static async Task Pump(Wire from,Wire to,Link link) {
  while(from.Count>0 || await from.Fill()>0) { int n=from.Count; await to.Stream.WriteAsync(from.Data,from.Start,n); from.Start=from.End; if(link!=null) Interlocked.Add(ref link.Bytes,n); }
 }
 async Task<bool> Fetch(Wire client,Uri uri,bool head,string request,bool keep) {
  for(bool reuse=true;;reuse=false) {
   var route=await Open(uri.DnsSafeHost,uri.Port,reuse); var server=route.Wire; bool reusable=false;
   try {
    string header=null;
    try { await server.Send(request); header=await server.Header(); } catch(Exception) { if(!route.Reused) throw; }
    // A kept connection can expire just as it is picked. The client has received nothing yet, so repeat the GET/HEAD on a new connection.
    if(header==null && server.Count==0) { if(route.Reused) continue; throw new IOException("The server closed the connection without replying"); }
    Reply reply=null;
    while(header!=null) {
     reply=Reply.Parse(header,head,keep); client.Replied=true;
     if(reply==null || reply.Status<100 || reply.Status>=200 || reply.Status==101) break;
     await client.Send(header); header=await server.Header(); reply=null; // An interim reply; the real one follows.
    }
    if(reply==null || reply.Status==101) { client.Replied=true; if(header!=null) await client.Send(header); await Pump(server,client,route.Link); return false; }
    await client.Send(reply.Head); Interlocked.Add(ref route.Link.Bytes,header.Length);
    await Body(server,client,reply,route.Link); reusable=reply.KeepServer && server.Count==0; return reply.KeepClient;
   } finally { Close(route,reusable); }
  }
 }
 static async Task Body(Wire from,Wire to,Reply reply,Link link) {
  long left=reply.Length; var chunks=reply.Chunked?new Chunks():null; if(chunks==null && left<0) { await Pump(from,to,link); return; }
  while(chunks!=null?!chunks.Done:left>0) {
   if(from.Count==0 && await from.Fill()==0) throw new IOException("The server closed the connection before the download finished");
   int n=chunks!=null?chunks.Take(from.Data,from.Start,from.Count):(int)Math.Min(left,from.Count);
   await to.Stream.WriteAsync(from.Data,from.Start,n); from.Start+=n; if(chunks==null) left-=n; Interlocked.Add(ref link.Bytes,n);
  }
 }
}
public class MainForm:Form {
 CheckedListBox list=new CheckedListBox(); Label info=new Label(); TextBox log=new TextBox(); CheckBox enabled=new CheckBox(); Proxy proxy; Link[] links;
 Button setup=new Button{Text="Setup now"},restore=new Button{Text="Restore settings"}; Label setupStatus=new Label(); bool settingUp;
 public MainForm() {
  Text="DualLink - download connection helper"; ClientSize=new Size(660,605); Font=new Font("Segoe UI",10); StartPosition=FormStartPosition.CenterScreen; FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
  var title=new Label{Text="DualLink",Font=new Font("Segoe UI",22,FontStyle.Bold),Location=new Point(20,15),Size=new Size(600,45)};
  var desc=new Label{Text="Use your Ethernet and Wi-Fi connections together for downloads.",Location=new Point(22,65),Size=new Size(610,30)};
  var group=new GroupBox{Text="Set up this PC",Location=new Point(22,100),Size=new Size(612,132)};
  setupStatus.SetBounds(14,25,582,48); setup.SetBounds(14,82,145,34); restore.SetBounds(171,82,160,34);
  group.Controls.AddRange(new Control[]{setupStatus,setup,restore});
  list.SetBounds(22,247,612,86); list.CheckOnClick=true;
  enabled.Text="Combine selected connections"; enabled.SetBounds(22,344,370,30); enabled.Checked=true;
  info.SetBounds(22,382,612,85); log.SetBounds(22,475,612,105); log.Multiline=true; log.ReadOnly=true; log.ScrollBars=ScrollBars.Vertical;
  Controls.AddRange(new Control[]{title,desc,group,list,enabled,info,log}); links=Link.Discover(); foreach(var l in links) list.Items.Add(l,true);
  proxy=new Proxy(links,WriteLog); var ready=Handle; // The proxy logs from other threads, which needs the window handle to exist first.
  try { proxy.Start(); } catch(Exception e) { MessageBox.Show("Cannot start proxy: "+e.Message); Shown+=(s,a)=>Close(); return; }
  WriteLog("Ready. Keep DualLink open while IDM or Steam uses it. Setup saves the previous settings on this PC.");
  setup.Click+=async(s,a)=>await SetupPc(false); restore.Click+=async(s,a)=>await SetupPc(true); Activated+=(s,a)=>RefreshSetup(); RefreshSetup();
  list.ItemCheck+=(s,a)=>BeginInvoke((Action)UpdateLinks); enabled.CheckedChanged+=(s,a)=>UpdateLinks();
  var timer=new System.Windows.Forms.Timer{Interval=1000}; timer.Tick+=(s,a)=>{ var sb=new StringBuilder("Proxy: 127.0.0.1:17891"+(enabled.Checked?" | Combined mode":" | Single connection mode")+"\r\n"); foreach(var l in links) { long n=Interlocked.Read(ref l.Bytes); sb.AppendFormat("{0}: {1:F2} MB/s | {2:F1} MB received | {3} connections\r\n",l.Name,(n-l.Previous)/1000000.0,n/1000000.0,l.Active); l.Previous=n; } info.Text=sb.ToString(); }; timer.Start();
  FormClosing+=(s,a)=>{ if(settingUp) { a.Cancel=true; return; } if(MessageBox.Show("Closing stops the local proxy. IDM and Steam need DualLink open while using its settings. To return to your previous settings, exit those apps and click Restore settings first. Close now?","Close DualLink",MessageBoxButtons.YesNo)!=DialogResult.Yes) { a.Cancel=true; return; } timer.Stop(); proxy.Stop(); };
 }
 void RefreshSetup() {
  if(settingUp) return;
  try {
   string idm=PcSetup.FindIdm(),steam=PcSetup.FindSteam();
   setupStatus.Text="IDM: "+(idm==null?"not found":PcSetup.IdmReady()?"ready":"found")+"     |     Steam: "+(steam==null?"not found":PcSetup.SteamReady(steam)?"ready":"found")+"\r\nExit IDM and Steam before setup. Steam may ask for administrator access.";
   restore.Enabled=File.Exists(PcSetup.IdmBackup) || (steam!=null && File.Exists(PcSetup.SteamBackup(steam)));
  } catch(Exception error) { setupStatus.Text="Could not read app settings: "+error.Message; WriteLog(setupStatus.Text); }
 }
 async Task SetupPc(bool undo) {
  string idm,steam;
  try {
   idm=PcSetup.FindIdm(); steam=PcSetup.FindSteam();
   if(undo) { if(!File.Exists(PcSetup.IdmBackup)) idm=null; if(steam!=null && !File.Exists(PcSetup.SteamBackup(steam))) steam=null; }
   if(idm==null && steam==null) { MessageBox.Show(undo?"No saved settings were found on this PC.":"IDM and Steam were not found. Install and open one of them once, exit it, then click Setup now again.","DualLink setup"); return; }
   if(!undo && proxy.Links.Length==0) { MessageBox.Show("Select an active Ethernet or Wi-Fi connection first.","DualLink setup"); return; }
   if(idm!=null && (undo || !PcSetup.IdmReady())) PcSetup.RequireClosed("IDMan"); if(steam!=null && (undo || !PcSetup.SteamReady(steam))) PcSetup.RequireClosed("steam");
  } catch(Exception error) { MessageBox.Show(error.Message,"DualLink setup",MessageBoxButtons.OK,MessageBoxIcon.Information); return; }
  settingUp=true; setup.Enabled=false; restore.Enabled=false; setupStatus.Text=undo?"Restoring the previous settings...":"Setting up this PC...";
  var results=new List<string>(); bool failed=false;
  try {
   if(idm!=null) try { results.Add(PcSetup.ConfigureIdm(undo)); } catch(Exception error) { failed=true; results.Add("IDM: "+error.Message); }
   else if(!undo) results.Add("IDM: not installed; skipped.");
   if(steam!=null) try { results.Add(await PcSetup.ConfigureSteam(steam,undo)); } catch(System.ComponentModel.Win32Exception error) { failed=true; results.Add(error.NativeErrorCode==1223?"Steam: administrator request was cancelled; setup is incomplete.":"Steam: "+error.Message); }
   catch(Exception error) { failed=true; results.Add("Steam: "+error.Message); }
   else if(!undo) results.Add("Steam: not installed; skipped.");
   foreach(var result in results) WriteLog(result);
   string note=undo?"You can reopen the apps now. Restored settings are whatever you used before setup.":"Keep DualLink open, then reopen the configured apps. Steam's proxy also affects its Store and other online features.";
   MessageBox.Show(string.Join("\r\n\r\n",results)+"\r\n\r\n"+note,failed?"DualLink - needs attention":undo?"Settings restored":"DualLink setup",MessageBoxButtons.OK,failed?MessageBoxIcon.Warning:MessageBoxIcon.Information);
  } finally { settingUp=false; setup.Enabled=true; RefreshSetup(); }
 }
 void UpdateLinks() { var chosen=list.CheckedItems.Cast<Link>().ToArray(); proxy.Links=enabled.Checked?chosen:chosen.Take(1).ToArray(); WriteLog("New connections will use "+string.Join(", ",proxy.Links.Select(x=>x.Name))+". Restart a download to change existing connections."); }
 void WriteLog(string text) { if(IsDisposed) return; if(InvokeRequired) { try { BeginInvoke((Action)(()=>WriteLog(text))); } catch {} return; } if(log.TextLength>12000) log.Clear(); log.AppendText(DateTime.Now.ToString("HH:mm:ss")+" "+text+Environment.NewLine); }
 [STAThread] public static void Main(string[] args) {
  if(args.Length==2 && (args[0]=="--setup-steam" || args[0]=="--restore-steam")) { Environment.ExitCode=PcSetup.SteamHelper(args[1],args[0]=="--restore-steam"); return; }
  if(args.Length>0 && args[0]=="--probe") { var result=new List<string>(); foreach(var link in Link.Discover()) try { using(var c=Proxy.Connect(link,"www.cloudflare.com",80).GetAwaiter().GetResult()) { var s=c.GetStream(); s.ReadTimeout=10000; var b=Encoding.ASCII.GetBytes("GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n"); s.Write(b,0,b.Length); string response=new StreamReader(s).ReadToEnd(); result.Add(link+"\r\n"+response); } } catch(Exception e) { result.Add(link+": "+e.Message); } File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"probe.txt"),result); return; }
  Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new MainForm());
 }
}

