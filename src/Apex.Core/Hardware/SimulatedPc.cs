using Apex.Core.Native;

namespace Apex.Core.Hardware;

/// <summary>Made-up PCs for tests, so every brand is exercised on one machine. Never used in normal operation.</summary>
public static class SimulatedPc
{
    static CpuSet[] Threads(int count, Func<int, int> efficiency, Func<int, int> llc, Func<int, long> l3Mb, int perCore = 2) =>
        Enumerable.Range(0, count).Select(i => new CpuSet((uint)(256 + i), i, i / perCore * perCore, efficiency(i)) { Llc = llc(i), L3 = l3Mb(i) << 20 }).ToArray();
    static GpuInfo Gpu(string name, string vendor, long vramGb, long windowMb) =>
        new(name, vendor, "1.0", DateTime.Now.AddDays(-20), $@"PCI\VEN_{vendor switch { "NVIDIA" => "10DE", "AMD" => "1002", _ => "8086" }}&DEV_0000\SIM") { Vram = vramGb << 30, Window = windowMb << 20 };
    static HardwareInfo Pc(CpuInfo cpu, GpuInfo[] gpus, bool laptop = false, (bool, bool)? hags = null) => new()
    {
        WindowsName = "Simulated PC", Board = "Simulated", Bios = "1.0", Cpu = cpu, Gpus = gpus, IsLaptop = laptop, Scheduling = hags ?? (true, true), MemorySlots = 2,
        Memory = [new("A", 8L << 30, 6000, 6000, "SIM", "SIM"), new("B", 8L << 30, 6000, 6000, "SIM", "SIM")], Disks = [new(0, "Simulated SSD", "SSD", "NVMe", 1L << 40, "Healthy", "C:", true)],
        Displays = [new(@"\\.\SIMULATED1", 1, 2560, 1440, 60, [60, 144])]
    };

    public static readonly Dictionary<string, HardwareInfo> All = new()
    {
        ["intel-hybrid+radeon"] = Pc(new("Intel Core i7-14700K", 20, 28, 3400, Threads(28, i => i < 16 ? 1 : 0, _ => 0, _ => 33)), [Gpu("AMD Radeon RX 7800 XT", "AMD", 16, 256), Gpu("Intel(R) UHD Graphics 770", "Intel", 0, 256)]),
        ["intel+arc"] = Pc(new("Intel Core i5-12400F", 6, 12, 2500, Threads(12, _ => 0, _ => 0, _ => 18)), [Gpu("Intel(R) Arc(TM) B580 Graphics", "Intel", 12, 12288)]),
        ["x3d-dual+radeon"] = Pc(new("AMD Ryzen 9 9950X3D 16-Core Processor", 16, 32, 4300, Threads(32, _ => 0, i => i < 16 ? 0 : 16, i => i < 16 ? 96 : 32)), [Gpu("AMD Radeon RX 9070 XT", "AMD", 16, 16384), Gpu("AMD Radeon(TM) Graphics", "AMD", 1, 256)]),
        ["x3d-single+nvidia"] = Pc(new("AMD Ryzen 7 9800X3D 8-Core Processor", 8, 16, 4700, Threads(16, _ => 0, _ => 0, _ => 96)), [Gpu("NVIDIA GeForce RTX 4070", "NVIDIA", 12, 16384)]),
        ["ryzen-old+polaris"] = Pc(new("AMD Ryzen 5 3600 6-Core Processor", 6, 12, 3600, Threads(12, _ => 0, i => i < 6 ? 0 : 6, _ => 16)), [Gpu("Radeon RX 580 Series", "AMD", 8, 256)], hags: (false, false)),
        ["amd-laptop"] = Pc(new("AMD Ryzen AI 9 HX 370 w/ Radeon 890M", 12, 24, 2000, Threads(24, i => i < 8 ? 1 : 0, i => i < 8 ? 0 : 8, i => i < 8 ? 16 : 8)), [Gpu("NVIDIA GeForce RTX 4060 Laptop GPU", "NVIDIA", 8, 8192), Gpu("AMD Radeon(TM) 890M Graphics", "AMD", 0, 256)], true),
        ["intel-laptop-igpu"] = Pc(new("Intel Core Ultra 7 155H", 16, 22, 3800, Threads(22, i => i < 12 ? 2 : i < 20 ? 1 : 0, _ => 0, i => i < 20 ? 24 : 0)), [Gpu("Intel(R) Arc(TM) Graphics", "Intel", 0, 256)], true),
        ["no-gpu"] = Pc(new("Intel Core i3-4130", 2, 4, 3400, Threads(4, _ => 0, _ => 0, _ => 3)), [], hags: (false, false)),
        ["unknown"] = new() { Cpu = new("Unknown", 1, 1, 0, []) },
    };
}