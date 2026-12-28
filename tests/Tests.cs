// Stand-ins for game objects. Run the production trigger logic without Unity.
using System;
using System.Reflection.Emit;
namespace HarmonyLib
{
    class CodeInstruction
    {
        public OpCode opcode;
        public object operand;
        public bool Calls(object method) { return false; }
    }
    static class AccessTools { public static object Method(Type t, string s, Type[] args=null) { return null; } }
}
namespace Rewired
{
    class Player
    {
        public bool GetButton(string name) { return false; }
        public bool GetButtonDown(string name) { return false; }
    }
}
namespace UnityEngine
{
    static class Time { public static float time; public static int frameCount = 1; }
    static class Application { public static bool isFocused = true; }
}
class FlareEjector {}
class RadarJammer {}
class ChaffEjector {}
class CountermeasureManager
{
    public byte? activeIndex = 0;
    public object[] items = {new object(), new ChaffEjector(), new RadarJammer(), new ChaffEjector(), new FlareEjector()};
    public object GetActiveCountermeasure() { return items[activeIndex.Value]; }
    public int StationCount { get { return items.Length; } }
    public void UpdateHUD() {}
}
class Aircraft
{
    public static implicit operator bool(Aircraft a) { return a != null; }
    public bool disabled = false, countermeasureTrigger;
    public float radarAlt = 100;
    public CountermeasureManager countermeasureManager = new CountermeasureManager();
    public void Countermeasures(bool on, byte? index)
    { countermeasureTrigger = on; countermeasureManager.activeIndex = index; }
}
static class GameManager
{
    public static Aircraft local = new Aircraft();
    public static bool IsLocalAircraft(Aircraft a) { return a == local; }
    public static bool GetLocalAircraft(out Aircraft a) { a = local; return true; }
}
namespace CnoEvil.Core
{
    static class CountermeasureProgram { public static bool running; public static bool Runs(Aircraft a) { return running; } }
    static class DecoyDispenserSetup { public static bool IsDecoyIndex(CountermeasureManager m, int i) { return i == 1; } }
}
namespace CnoEvil.Config
{
    static class CnoEvilConfig { public static bool IsModActive { get; set; } }
}
namespace CnoEvil.Patches
{
    static class CountermeasureManager_NextCountermeasure_Patch
    {
        public static int blocked = -1;
        public static bool Blocked(CountermeasureManager m, int i) { return i == blocked; }
    }
}
namespace NoHotas
{
    public sealed partial class Plugin
    {
        static Plugin self = new Plugin();
        public static implicit operator bool(Plugin p) { return p != null; }
        class Log { public void LogError(Exception e) { throw e; } }
        readonly Log Logger = new Log();
        bool open = false;
        int held;
        int Held(Rewired.Player p) { return held; }
        bool AdvancedTrigger() { return false; }
        bool AdvancedCycle() { return false; }
        static void Check(int button, bool expected, int station, float dt = .2f, bool native = false)
        {
            UnityEngine.Time.time += dt;
            self.held = button;
            bool result = self.ReadTrigger(new Rewired.Player(), native);
            var a = GameManager.local;
            if (result != expected || a.countermeasureManager.activeIndex != station)
                throw new Exception("Unexpected trigger or station for button " + button);
            a.Countermeasures(result, a.countermeasureManager.activeIndex);
        }
        static void Main()
        {
            Check(0,true,4);
            Check(1,true,2);
            Check(2,true,1);
            Check(-1,false,0);
            Check(3,false,0);
            Console.WriteLine("Stock aircraft simulations passed without CNO.");
            cno = new CnoSupport(typeof(Plugin).Assembly);
            Check(3,false,0);
            CnoEvil.Config.CnoEvilConfig.IsModActive = true;
            string[] actions = {"Next Countermeasure","Throttle","Next Weapon","Pan View","Move Map Vertical","Pause"};
            if (Categories.Length != 7 || Categories[6] != "Mods") throw new Exception("Missing Mods tab");
            for (int i=0; i<actions.Length; i++)
                if (Group(actions[i]) != i) throw new Exception("Category: " + actions[i]);
            int[] stations = {4,2,3,1};
            for (int i=0; i<stations.Length; i++)
            {
                Check(Requested(true,true,true) ? i : -1,true,stations[i]);
                Check(Requested(true,false,true) ? i : -1,true,stations[i],.03f);
                Check(Requested(true,false,true) ? i : -1,false,0,.09f);
                Check(Requested(true,false,true) ? i : -1,false,0);
                Check(Requested(true,true,true) ? i : -1,true,stations[i]);
                Check(-1,false,0);
                Check(Requested(false,true,true) ? i : -1,true,stations[i]);
                Check(Requested(false,false,true) ? i : -1,true,stations[i]);
                Check(Requested(false,false,false) ? i : -1,false,0);
            }
            Console.WriteLine("Category, tap, re-press and hold checks passed.");
            Check(0,true,4);
            Check(-1,true,4,.02f);
            Check(-1,false,0);
            Check(1,true,2);
            Check(2,true,3);
            Check(3,true,1);
            Check(-1,false,0);
            CnoEvil.Patches.CountermeasureManager_NextCountermeasure_Patch.blocked = 3;
            Check(2,false,0);
            CnoEvil.Core.CountermeasureProgram.running = true;
            Check(0,false,0);
            CnoEvil.Core.CountermeasureProgram.running = false;
            Check(0,true,0,.2f,true);
            GameManager.local.radarAlt = .1f;
            Check(0,false,0);
            GameManager.local.radarAlt = 100;
            GameManager.local.countermeasureManager.items[2] = new object();
            Check(1,false,0);
            Console.WriteLine("Direct button simulations passed.");
        }
    }
}
