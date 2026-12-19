using System;

namespace SimRacingHub.Models
{
    public enum VirtualOutputAxis
    {
        X = 0,
        Y = 1,
        Z = 2,
        Rx = 3,
        Ry = 4,
        Rz = 5,
        Slider0 = 6,
        Slider1 = 7
    }

    public readonly record struct OutputAxisMap(
        VirtualOutputAxis Steer = VirtualOutputAxis.X,
        VirtualOutputAxis Gas = VirtualOutputAxis.Y,
        VirtualOutputAxis Brake = VirtualOutputAxis.Z,
        VirtualOutputAxis Clutch = VirtualOutputAxis.Rz)
    {
        public static OutputAxisMap Default => new(
            VirtualOutputAxis.X,
            VirtualOutputAxis.Y,
            VirtualOutputAxis.Z,
            VirtualOutputAxis.Rz);

        // Madness Engine (Automobilista 2 / Project CARS 2) treats X+Y/Z as a 2D analog stick
        // with radial deadzone and menu scrolling, so pedals are placed on slider/rotation axes.
        public static OutputAxisMap Ams2Default => new(
            VirtualOutputAxis.X,
            VirtualOutputAxis.Slider0,
            VirtualOutputAxis.Slider1,
            VirtualOutputAxis.Rz);

        public static readonly VirtualOutputAxis[] AllAxes =
        [
            VirtualOutputAxis.X,
            VirtualOutputAxis.Y,
            VirtualOutputAxis.Z,
            VirtualOutputAxis.Rx,
            VirtualOutputAxis.Ry,
            VirtualOutputAxis.Rz,
            VirtualOutputAxis.Slider0,
            VirtualOutputAxis.Slider1
        ];

        public OutputAxisMap Normalized() => new(
            Enum.IsDefined(Steer) ? Steer : VirtualOutputAxis.X,
            Enum.IsDefined(Gas) ? Gas : VirtualOutputAxis.Y,
            Enum.IsDefined(Brake) ? Brake : VirtualOutputAxis.Z,
            Enum.IsDefined(Clutch) ? Clutch : VirtualOutputAxis.Rz);

        public bool Contains(VirtualOutputAxis axis) =>
            Steer == axis || Gas == axis || Brake == axis || Clutch == axis;

        public bool HasDuplicates =>
            Steer == Gas || Steer == Brake || Steer == Clutch ||
            Gas == Brake || Gas == Clutch || Brake == Clutch;

        public static string FormatLabel(VirtualOutputAxis axis) => axis switch
        {
            VirtualOutputAxis.X => "X",
            VirtualOutputAxis.Y => "Y",
            VirtualOutputAxis.Z => "Z",
            VirtualOutputAxis.Rx => "Rx",
            VirtualOutputAxis.Ry => "Ry",
            VirtualOutputAxis.Rz => "Rz",
            VirtualOutputAxis.Slider0 => "Sl0",
            VirtualOutputAxis.Slider1 => "Sl1",
            _ => axis.ToString()
        };
    }
}
