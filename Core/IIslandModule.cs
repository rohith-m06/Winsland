 using System.Windows;

namespace Winsland
{
    public interface IIslandModule
    {
        string Name { get; }
        bool IsActive { get; }
        bool ShouldAlert { get; }
        FrameworkElement Visual { get; }
        double MinPillWidth { get; }
        void AlertHandled();
        void ResetToPillState();
        double MeasureDesiredPillWidth();
    }
}
