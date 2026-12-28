using System;
using System.Collections.Generic;

namespace NoHotas
{
    internal enum Gesture { Hold, Tap, Toggle, Long, Double, SwitchOn, SwitchOff }

    [Serializable]
    internal sealed class Binding
    {
        public string action;
        public string shiftDevice="";
        public int button=-1, shift=-1;
        public Gesture gesture;
        [NonSerialized] internal ButtonState state;

        public bool SameInput(Binding other)
        {
            if (button!=other.button || !SameLayer(other)) return false;
            if (gesture==other.gesture) return true;
            if (gesture==Gesture.SwitchOn && other.gesture==Gesture.SwitchOff ||
                gesture==Gesture.SwitchOff && other.gesture==Gesture.SwitchOn) return false;
            return !Timed(gesture) || !Timed(other.gesture);
        }

        public bool SameLayer(Binding other)
        {
            return shift==other.shift && (shift<0 || (shiftDevice??"")== (other.shiftDevice??""));
        }

        static bool Timed(Gesture g) { return g==Gesture.Tap || g==Gesture.Double || g==Gesture.Long; }
    }

    internal struct ButtonState
    {
        internal bool value, down, up;
        bool ready, armed, wasHeld, latched, pending, second;
        float started, lastRelease;
        const float LongTime=.5f, DoubleTime=.30f;

        public void Step(Gesture gesture, bool held, bool layer, float now, bool hasDouble, bool hasLong)
        {
            bool before=value;
            value=down=up=false;
            // A switch already on at spawn/reconnect must not issue a command.
            if (!ready)
            {
                ready=true;
                wasHeld=held;
                armed=held && layer && gesture==Gesture.SwitchOff;
                return;
            }
            bool press=held && !wasHeld && layer;
            bool release=!held && wasHeld && armed;
            wasHeld=held;
            if (pending && now-lastRelease>DoubleTime)
            {
                if (gesture==Gesture.Tap) value=true;
                pending=false;
            }
            if (press)
            {
                started=now;
                armed=true;
                second=pending;
                pending=false;
                if (gesture==Gesture.Toggle) latched=!latched;
            }
            // A gesture belongs to the layer where the press began.
            switch (gesture)
            {
                case Gesture.Hold: value=armed && held; break;
                case Gesture.Toggle: value=latched; break;
                case Gesture.SwitchOn: value=press; break;
                case Gesture.SwitchOff: value=release; break;
                case Gesture.Long: value=armed && held && now-started>=LongTime; break;
                case Gesture.Tap:
                case Gesture.Double:
                    if (release && (!hasLong || now-started<LongTime))
                    {
                        if (second) value=gesture==Gesture.Double;
                        else if (hasDouble) { pending=true; lastRelease=now; }
                        else value=true;
                    }
                    break;
            }
            if (release) armed=false;
            down=value && !before;
            up=!value && before;
        }
    }

    [Serializable]
    internal sealed class AxisTune
    {
        public string action;
        public int element=-1, dead, saturation=100, gain=100, curve, idle, burner=100;
        public bool invert;
        public bool Valid()
        {
            return element>=0 && dead>=0 && dead<=40 && saturation>=50 && saturation<=100 &&
                gain>=25 && gain<=150 && curve>=-75 && curve<=100 && idle>=0 && idle<=40 &&
                burner>=55 && burner<=100;
        }

        public float Output(float input, bool signedThrottle)
        {
            double x=Math.Max(-1,Math.Min(1,invert ? -input : input));
            bool throttle=action=="Throttle";
            bool brake=action=="Airbrake";
            bool unipolar=throttle || brake || action=="Custom Axis 1";
            double v=unipolar ? (brake || (throttle && signedThrottle) ? (x+1)*.5 : Math.Max(0,x)) : Math.Abs(x);
            v=Math.Max(0,Math.Min(1,(v*100-dead)/(saturation-dead)));
            v=Math.Min(1,Math.Pow(v,Math.Pow(2,curve/100.0))*gain/100.0);
            if (throttle)
            {
                // The game's throttle gauge treats exactly 1.0 as afterburner.
                v=Math.Max(0,Math.Min(1,(v*100-idle)/(burner-idle)));
                return (float)(signedThrottle ? v*2-1 : v);
            }
            return (float)(!unipolar && x<0 ? -v : v);
        }
    }

    internal static class SplitBrake
    {
        internal static void Encode(float command,float yaw,float yawFactor,float max,
            out float jobThrottle,out float jobLimit)
        {
            float target=Math.Max(0f,Math.Min(1f,command+yaw*yawFactor));
            jobThrottle=target>0f ? 0f : 1f;
            jobLimit=target>0f ? max*target : max;
        }
    }

    internal struct BrakeState
    {
        bool armed, automatic, latched;
        float landingAxis;

        public float Step(bool autoEnabled, bool gear, float height, float speed, float throttle,
            bool held, bool togglePress, float axis)
        {
            if (height>5f) armed=true;
            bool touchdown=armed && height<=.2f;
            if (touchdown) armed=false;
            if (!autoEnabled || !gear || throttle>.25f || height>2f || speed<5f)
                automatic=false;
            else if (touchdown && speed>=15f && !held && !latched && axis<.05f)
            {
                automatic=true;
                landingAxis=axis;
            }
            if (togglePress) latched=!automatic && !latched;
            if (held || togglePress || Math.Abs(axis-landingAxis)>.05f) automatic=false;
            return held || latched || automatic ? 1f : axis;
        }
    }

    [Serializable]
    internal sealed class Setup
    {
        public string aircraft="";
        public bool toggleBrake, landingBrake, hideBrake;
        public List<Binding> buttons=new List<Binding>();
        public List<AxisTune> axes=new List<AxisTune>();
        public void Reset() { foreach (var b in buttons) b.state=new ButtonState(); }
    }

    [Serializable]
    internal sealed class Profiles
    {
        public int version=1;
        public List<Setup> items=new List<Setup> { new Setup() };
        public Setup For(string aircraft)
        {
            foreach (var p in items) if (p.aircraft==aircraft) return p;
            return items[0];
        }
    }
}
