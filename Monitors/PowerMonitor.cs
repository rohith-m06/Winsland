using System;
using Microsoft.Win32;

namespace Winsland
{
    public class PowerDataPacket
    {
        public bool IsCharging { get; set; }
        public int BatteryPercentage { get; set; }
    }

    public class PowerMonitor
    {
        private readonly Action<PowerDataPacket> _onPowerDataChanged;

        public PowerMonitor(Action<PowerDataPacket> onPowerDataChanged)
        {
            _onPowerDataChanged = onPowerDataChanged;
            SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
        }

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange)
            {
                VerifyCurrentPowerState();
            }
        }

        public void VerifyCurrentPowerState()
        {
            var powerStatus = System.Windows.Forms.SystemInformation.PowerStatus;
            bool isCharging = powerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
            int percentage = (int)(powerStatus.BatteryLifePercent * 100);

            if (percentage > 100) percentage = 100;
            if (percentage < 0) percentage = 0;

            var packet = new PowerDataPacket
            {
                IsCharging = isCharging,
                BatteryPercentage = percentage
            };

            _onPowerDataChanged?.Invoke(packet);
        }

        public void Disconnect()
        {
            SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
        }
    }
}
