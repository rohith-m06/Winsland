using System;
using Microsoft.Win32;

namespace Winsland
{
    // A clean structured data packet to pass both state and percentage together
    public class PowerDataPacket
    {
        public bool IsCharging { get; set; }
        public int BatteryPercentage { get; set; }
    }

    public class PowerMonitor
    {
        // Changed our communication bridge to pass the entire data packet back up to the UI
        private readonly Action<PowerDataPacket> _onPowerDataChanged;

        public PowerMonitor(Action<PowerDataPacket> onPowerDataChanged)
        {
            _onPowerDataChanged = onPowerDataChanged;

            // Hook directly into the unmanaged Windows Power System Event Bus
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
            // 1. Query the unmanaged Windows kernel for system power settings
            var powerStatus = System.Windows.Forms.SystemInformation.PowerStatus;

            // 2. Evaluate if the cable line status is online
            bool isCharging = powerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;

            // 3. Extract the actual floating point battery life value (returns 0.0 to 1.0) 
            // and convert it into a clean whole integer percentage (0 to 100)
            int percentage = (int)(powerStatus.BatteryLifePercent * 100);

            // Safety cap clamp to ensure it stays within bounds
            if (percentage > 100) percentage = 100;
            if (percentage < 0) percentage = 0;

            // 4. Construct our data packet
            var packet = new PowerDataPacket
            {
                IsCharging = isCharging,
                BatteryPercentage = percentage
            };

            // 5. Fire it straight across the bridge to the UI layout thread
            _onPowerDataChanged?.Invoke(packet);
        }

        public void Disconnect()
        {
            SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
        }
    }
}