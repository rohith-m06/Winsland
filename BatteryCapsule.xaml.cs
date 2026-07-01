using System;
using System.Windows.Controls;

namespace Winsland
{
    // Explicitly define it as a WPF UserControl to stop conflicts
    public partial class BatteryCapsule : System.Windows.Controls.UserControl
    {
        public BatteryCapsule()
        {
            InitializeComponent();
        }

        public void UpdatePowerDisplay(bool isCharging, int percentage)
        {
            IslandStatusText.Text = isCharging
                ? $"⚡ Charging {percentage}%"
                : $"🔋 Battery {percentage}%";
        }
    }
}