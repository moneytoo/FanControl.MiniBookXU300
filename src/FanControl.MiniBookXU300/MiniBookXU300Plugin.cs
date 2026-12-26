using System;
using FanControl.Plugins;

namespace FanControl.MiniBookXU300;

public sealed class MiniBookXU300Plugin : IPlugin2
{
    // FanControl stores user settings under "<plugin name>/<sensor id>".
    private const string PluginName = "MiniBook X";
    private const string TemperatureId = "ec/temperature";
    private const string RpmId = "fan/rpm";
    private const string ControlId = "fan/control";

    private readonly IPluginLogger _logger;
    private readonly PluginSensor _temperature = new(TemperatureId, "MiniBook X EC");
    private readonly PluginSensor _rpm = new(RpmId, "MiniBook X Fan");
    private readonly PluginControlSensor _control;

    public MiniBookXU300Plugin(IPluginLogger logger)
    {
        _logger = logger;
        _control = new PluginControlSensor(this, ControlId, "MiniBook X Fan", PluginName + "/" + RpmId);
    }

    public string Name => PluginName;

    internal FanController? Fan { get; private set; }

    public void Initialize()
    {
        Close();

        if (!Machine.IsSupported(out string product))
        {
            Log("unsupported model: " + product);
            return;
        }

        AcpiEc? ec = null;
        try
        {
            ec = new AcpiEc();
            var fan = new FanController(ec, Log);
            fan.Open();
            Fan = fan;
            Log($"initialized, EC temperature {fan.Temperature} C");
        }
        catch (Exception ex)
        {
            ec?.Dispose();
            Log("initialization failed: " + ex.Message);
        }
    }

    public void Load(IPluginSensorsContainer container)
    {
        if (Fan == null) return;
        container.TempSensors.Add(_temperature);
        container.FanSensors.Add(_rpm);
        container.ControlSensors.Add(_control);
    }

    public void Update()
    {
        FanController? fan = Fan;
        if (fan == null) return;
        fan.Update();
        _temperature.Value = fan.Temperature;
        _rpm.Value = fan.Rpm;
        _control.Value = fan.AppliedPercent;
    }

    public void Close()
    {
        Fan?.Dispose();
        Fan = null;
    }

    private void Log(string message) => _logger.Log($"[{PluginName}] {message}");
}
