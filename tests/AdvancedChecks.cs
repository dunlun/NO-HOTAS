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
        p.items.Add(new Setup {aircraft="A",toggleBrake=true,landingBrake=true,hideBrake=true});
        Check(p.For("A")==p.items[1] && p.For("B")==p.items[0],"profile fallback");
        Check(p.For("A").toggleBrake && p.For("A").landingBrake && p.For("A").hideBrake &&
            !p.For("B").toggleBrake && !p.For("B").landingBrake && !p.For("B").hideBrake,"aircraft brake settings");
        var t=new AxisTune {action="Pitch",element=3,dead=10,saturation=90,curve=100};
        Check(t.Valid() && t.Output(.05f,false)==0 && t.Output(.5f,false)==.25f &&
            t.Output(-1,false)==-1,"response");
        t.invert=true;
        Check(t.Output(1,false)==-1,"inversion");
        t=new AxisTune {action="Throttle",element=2,idle=10,burner=85};
        Check(t.Output(-.9f,true)==-1 && t.Output(.9f,false)==1 && t.Output(.85f,true)==1,"detents");
        t.gain=999;
        Check(!t.Valid(),"invalid gain");
        t=new AxisTune {action="Airbrake",element=1};
        Check(t.Output(-1,true)==0 && t.Output(0,false)==.5f && t.Output(1,false)==1,"full brake travel");
        t.invert=true;
        Check(t.Output(.5f,false)==.25f,"brake invert");
        var brake=new BrakeState();
        Check(brake.Step(true,true,0,50,0,false,false,0)==0,"no deployment at spawn");
        Check(brake.Step(true,true,10,50,0,false,false,0)==0,"idle clean");
        Check(brake.Step(true,true,.1f,50,0,false,false,0)==1,"touchdown");
        Check(brake.Step(true,true,.1f,50,0,false,true,0)==0,"cancel auto by toggle");
        Check(brake.Step(true,true,.1f,50,0,false,false,0)==0,"no repeat");
        Check(brake.Step(false,false,10,50,1,false,true,0)==1,"toggle at full throttle");
        Check(brake.Step(false,false,10,50,1,false,false,.35f)==1,"latched");
        Check(brake.Step(false,false,10,50,1,false,true,.35f)==.35f,"release to axis");
        Check(brake.Step(false,false,10,50,1,true,false,.35f)==1,"hold overrides axis");
        Check(brake.Step(false,true,0,50,0,false,false,0)==0,"landing disabled");
        foreach (var reason in new[]{"axis","speed","power","height","gear"})
        {
            brake.Step(true,true,10,50,0,false,false,0);
            Check(brake.Step(true,true,0,50,0,false,false,0)==1,"rearm");
            Check(brake.Step(true,reason!="gear",reason=="height"?3:0,reason=="speed"?3:50,
                reason=="power"?.5f:0,false,false,reason=="axis"?.2f:0)<1,"auto release "+reason);
        }
        Console.WriteLine("Airbrake axis, hold, toggle, landing and manual override checks passed.");
        foreach (float request in new[]{0f,.25f,.5f,1f})
        foreach (float yaw in new[]{-1f,0f,.5f,1f})
        foreach (float factor in new[]{-1f,0f,.75f})
        {
            float throttle,limit;
            SplitBrake.Encode(request,yaw,factor,40f,out throttle,out limit);
            Check(limit>0,"servo must run even when closing");
            float jobTarget=throttle==0 ? limit : 0f;
            Check(jobTarget==Math.Max(0,Math.Min(40,40*(request+yaw*factor))),"split target with yaw");
        }
        Console.WriteLine("Split braking: idle, partial and full commands with differential yaw passed.");
        Console.WriteLine("Gesture, layer, conflict, profile and axis checks passed.");
    }
}
