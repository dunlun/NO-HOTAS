namespace NoHotas
{
    public sealed partial class Plugin
    {
        static readonly string[] Categories = { "Defense", "Flight", "Weapons", "View", "Map", "Other", "Mods" };

        static int Group(string name)
        {
            string key = name.ToLowerInvariant();
            if (key.Contains("countermeasure") || key.Contains("jammer") || key.Contains("flare") ||
                key.Contains("chaff") || key.Contains("decoy")) return 0;
            if (key.Contains("map") || key.Contains("unit") || key.Contains("panel")) return 4;
            if (key.Contains("view") || key.Contains("look") || key.Contains("spectate") ||
                key.Contains("camera") || key.Contains("zoom") || key == "fov" || key == "center" ||
                key == "night vis" || key.StartsWith("move ")) return 3;
            if (key.Contains("weapon") || key.Contains("gun") || key.Contains("fire") ||
                key.Contains("radar") || key.Contains("turret") || key.Contains("target") ||
                key.Contains("select") || key.Contains("lock")) return 2;
            switch (key)
            {
                case "pitch": case "roll": case "yaw": case "brake": case "gear":
                case "eject": case "nav lights": case "axis modifier": case "flight assist":
                case "flaps": case "collective": case "airbrake": return 1;
            }
            if (key.Contains("throttle") || key.Contains("engine") || key.StartsWith("custom axis") ||
                key.Contains("trim") || key.Contains("rudder") || key.Contains("autopilot")) return 1;
            return 5;
        }
    }
}
