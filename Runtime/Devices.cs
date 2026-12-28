using System;
using System.Collections.Generic;
using Rewired;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        Controller captureDevice;
        readonly Dictionary<string,Controller> connected=new Dictionary<string,Controller>();

        void TrackDevices(Player player)
        {
            int count=0;
            bool changed=false;
            for (int i=0;i<=player.controllers.Joysticks.Count;i++)
            {
                var device=DeviceAt(player,i);
                if (device==null) continue;
                if (count==available.Count) { available.Add(device); changed=true; }
                else if (available[count]!=device) { available[count]=device; changed=true; }
                count++;
            }
            if (!changed && count==available.Count) return;
            available.RemoveRange(count,available.Count-count);
            foreach (var old in connected.Values)
            {
                if (available.Contains(old)) continue;
                devices.Remove(old);
                tapModes.Remove(old);
                modMaps.Remove(old);
                books.Remove(old);
                storage.Remove(old);
            }
            connected.Clear();
            foreach (var device in available) connected[DeviceKey(device)]=device;
            ResetPilot();
            confirmation=null;
            confirmImport=false;
            sampledFrame=-1;
            if (listening) { Cancel(); status="Devices changed. Capture cancelled."; }
            dirty=true;
        }

        Controller ShiftSource(Controller main,Binding b)
        {
            if (String.IsNullOrEmpty(b.shiftDevice)) return main;
            Controller source;
            return connected.TryGetValue(b.shiftDevice,out source) ? source : null;
        }

        bool ShiftHeld(Controller main,Binding b)
        {
            if (b.shift<0) return false;
            var source=ShiftSource(main,b);
            return source!=null && Physical(source,b.shift);
        }

        string ChordLabel(Binding b)
        {
            var source=ShiftSource(editing,b);
            string prefix=b.shift<0 ? "" : source==null ? "Offline + " :
                (source==editing ? "" : DeviceName(source)+": ")+Label(source,b.shift)+" + ";
            return prefix+Label(editing,b.button);
        }

        bool AdvancedTrigger()
        {
            return SamplePilot() && heldActions.Contains("Countermeasures");
        }

        bool AdvancedCycle() { return SamplePilot() && pressedActions.Contains("Next Countermeasure"); }

        void AddAdvancedUses(List<string> names,int id)
        {
            foreach (var device in available)
                foreach (var b in Book(device).For(scope).buttons)
                    if ((device==editing && b.button==id) || (b.shift==id && ShiftSource(device,b)==editing))
                        names.Add(DisplayAction(b.action)+" / "+b.gesture+(device==editing ? "" : " on "+DeviceName(device)));
        }
    }
}
