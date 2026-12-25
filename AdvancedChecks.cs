using System;
using NoHotas;

class AdvancedChecks
{
    static void Check(bool ok,string label)
    {
        if (!ok) throw new Exception(label);
    }

    static void Main()
    {
        var off=new ButtonState();
        off.Step(Gesture.SwitchOff,true,true,0,false,false);
        Check(!off.value,"startup");
        off.Step(Gesture.SwitchOff,false,true,.1f,false,false);
        Check(off.down,"switch released");
        off.Step(Gesture.SwitchOff,false,true,.2f,false,false);
        Check(off.up,"one pulse");
        var hold=new ButtonState();
        hold.Step(Gesture.Hold,false,true,0,false,false);
        hold.Step(Gesture.Hold,true,false,.1f,false,false);
        hold.Step(Gesture.Hold,true,true,.2f,false,false);
        Check(!hold.value,"changing modifier mid-press");
        hold.Step(Gesture.Hold,false,true,.3f,false,false);
        hold.Step(Gesture.Hold,true,true,.4f,false,false);
        hold.Step(Gesture.Hold,true,false,.5f,false,false);
        Check(hold.value && !hold.down,"layer ownership");
        foreach (var g in new[]{Gesture.Tap,Gesture.Double,Gesture.Long})
        {
            var s=new ButtonState();
            s.Step(g,false,true,0,true,true);
            s.Step(g,true,true,.1f,true,true);
            s.Step(g,false,true,.2f,true,true);
            Check(!s.value,"pending");
            s.Step(g,true,true,.3f,true,true);
            s.Step(g,false,true,.4f,true,true);
            Check(s.down==(g==Gesture.Double),"double");
            s.Step(g,true,true,1,true,true);
            s.Step(g,true,true,1.6f,true,true);
            Check(s.value==(g==Gesture.Long),"long");
            s.Step(g,false,true,2,true,true);
            s.Step(g,true,true,3,true,true);
            s.Step(g,false,true,3.1f,true,true);
            s.Step(g,false,true,3.5f,true,true);
            Check(s.down==(g==Gesture.Tap),"single");
        }
        var toggle=new ButtonState();
        toggle.Step(Gesture.Toggle,false,true,0,false,false);
        toggle.Step(Gesture.Toggle,true,true,1,false,false);
        toggle.Step(Gesture.Toggle,false,true,2,false,false);
        Check(toggle.value,"toggle stays active");
        toggle.Step(Gesture.Toggle,true,true,3,false,false);
        Check(toggle.up,"toggle off");
        var b=new Binding {action="Gear up",button=1,gesture=Gesture.SwitchOn};
        Check(!b.SameInput(new Binding {button=1,gesture=Gesture.SwitchOff}) &&
            b.SameInput(new Binding {button=1}) && !b.SameInput(new Binding {button=1,shift=3}),"conflicts");
        var chord=new Binding {button=1,shift=1,shiftDevice="Throttle"};
        Check(chord.SameLayer(new Binding {shift=1,shiftDevice="Throttle"}) &&
            !chord.SameInput(new Binding {button=1,shift=1,shiftDevice="Pedals"}) &&
            !chord.SameLayer(new Binding {shift=1}) &&
            new Binding {shift=2,shiftDevice=null}.SameLayer(new Binding {shift=2}),"modifier device identity");
        var p=new Profiles();
        p.items.Add(new Setup {aircraft="A"});
        Check(p.For("A")==p.items[1] && p.For("B")==p.items[0],"profile fallback");
        var t=new AxisTune {action="Pitch",element=3,dead=10,saturation=90,curve=100};
        Check(t.Valid() && t.Output(.05f,false)==0 && t.Output(.5f,false)==.25f &&
            t.Output(-1,false)==-1,"response");
        t.invert=true;
        Check(t.Output(1,false)==-1,"inversion");
        t=new AxisTune {action="Throttle",element=2,idle=10,burner=85};
        Check(t.Output(-.9f,true)==-1 && t.Output(.9f,false)==1 && t.Output(.85f,true)==1,"detents");
        t.gain=999;
        Check(!t.Valid(),"invalid gain");
        Console.WriteLine("Gesture, layer, conflict, profile and axis checks passed.");
    }
}
