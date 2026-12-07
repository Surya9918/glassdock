using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace GlassDock;
public static class SelfTest
{
    public static int Run()
    {
        string path=Environment.GetEnvironmentVariable("GLASSDOCK_TEST_REPORT")??Path.Combine(AppContext.BaseDirectory,"self-test.txt");var log=new StringBuilder();int errors=0;
        void Test(string name,Action action){try{action();log.AppendLine("PASS "+name);}catch(Exception e){errors++;log.AppendLine("FAIL "+name+": "+e.Message);}}
        Store.Root=Path.Combine(Path.GetTempPath(),"GlassDock-test-"+Guid.NewGuid().ToString("N"));
        Test("Settings round-trip and Unicode",()=>{Store.Load();Store.Settings.City="Bengaluru — ಕನ್ನಡ";Store.Settings.Reminders.Add(new(){Text="Test",Due=DateTimeOffset.Now.AddMinutes(1)});Store.Save();Store.Load();if(Store.Settings.City!="Bengaluru — ಕನ್ನಡ"||Store.Settings.Reminders.Count!=1)throw new Exception("Persistence mismatch");});
        Test("DPAPI encrypted storage round-trip",()=>{byte[] plain=Encoding.UTF8.GetBytes("private clipboard test");byte[] cipher=Store.Protect(plain);if(cipher.SequenceEqual(plain)||!Store.Protect(cipher,true).SequenceEqual(plain))throw new Exception("Encryption round-trip failed");});
        Test("Clipboard expiration retains pins",()=>{var c=new ClipboardService();c.Items.Add(new(){Text="expired",At=DateTimeOffset.Now.AddDays(-2)});c.Items.Add(new(){Text="pin",Pinned=true,At=DateTimeOffset.Now.AddDays(-2)});c.Prune();if(c.Items.Count!=1||!c.Items[0].Pinned)throw new Exception("Expiration mismatch");});
        Test("Clipboard bounds unpinned history",()=>{var c=new ClipboardService();for(int i=0;i<150;i++)c.Items.Add(new(){Text=i.ToString()});c.Prune();if(c.Items.Count!=100)throw new Exception("History bound failed");});
        Test("Atomic replacement produces valid JSON",()=>{string f=Path.Combine(Store.Root,"atomic.json");for(int i=0;i<20;i++)Store.AtomicWrite(f,JsonSerializer.SerializeToUtf8Bytes(new {value=i}));using var doc=JsonDocument.Parse(File.ReadAllBytes(f));if(doc.RootElement.GetProperty("value").GetInt32()!=19)throw new Exception("Atomic write failed");});
        Test("Live memory metrics are plausible",()=>{Native.Metrics();if(Native.Ram<=0||Native.Ram>100||Native.RamUsedGb<=0)throw new Exception("Invalid RAM metrics");});
        log.AppendLine($"\n{6-errors}/6 tests passed. Integration and visual testing are separate.");File.WriteAllText(path,log.ToString());return errors==0?0:1;
    }
}
