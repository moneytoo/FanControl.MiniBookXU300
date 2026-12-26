using FanControl.Plugins;

namespace FanControl.MiniBookXU300;

/// <summary>A reading that <see cref="MiniBookXU300Plugin.Update"/> refreshes.</summary>
internal sealed class PluginSensor(string id, string name) : IPluginSensor
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public float? Value { get; set; }

    public void Update() { }
}

internal sealed class PluginControlSensor(MiniBookXU300Plugin plugin, string id, string name, string pairedFanSensorId) : IPluginControlSensor2
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string PairedFanSensorId { get; } = pairedFanSensorId;
    public float? Value { get; set; }

    public void Set(float val)
    {
        plugin.Fan?.Set(val);
        Value = plugin.Fan?.AppliedPercent;
    }

    public void Reset()
    {
        plugin.Fan?.Reset();
        Value = null;
    }

    public void Update() { }
}
