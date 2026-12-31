using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace LucyAI
{
    // 1.13: what this PC can carry, read from Windows without administrator rights. Nothing leaves the PC.
    internal sealed class Hardware
    {
        // T0 weak CPU or little memory, T1 CPU, T2 small or integrated GPU, T3 GPU with 6-8 GB, T4 GPU with 12 GB or more.
        internal enum Tier { Weak, Cpu, SmallGpu, Gpu, BigGpu }

        internal sealed class Adapter
        {
            internal string Name = "";
            internal uint Vendor;
            internal double DedicatedGb, SharedGb;
            // Integrated graphics own little memory and borrow the rest from Windows.
            internal bool Integrated { get { return DedicatedGb < 1.4; } }
        }

        internal double RamGb, FreeRamGb;
        internal int Cores = 1, Threads = 1; // Physical and logical.
        internal bool Avx2 = true;
        internal List<Adapter> Adapters = new List<Adapter>();

        // The adapter with most memory of its own.
        internal Adapter Best { get { return Adapters.OrderByDescending(a => a.DedicatedGb).ThenByDescending(a => a.SharedGb).FirstOrDefault(); } }

        // Marketing sizes are a little larger than what the driver reports: an "8 GB" card shows about 7.8.
        internal Tier Level
        {
            get
            {
                var best = Best;
                if (best != null && best.DedicatedGb >= 11) return Tier.BigGpu;
                if (best != null && best.DedicatedGb >= 5.5) return Tier.Gpu;
                if (best != null && best.DedicatedGb >= 1.8) return Tier.SmallGpu;
                if (Cores < 4 || RamGb < 7) return Tier.Weak;
                return best != null && RamGb >= 15 ? Tier.SmallGpu : Tier.Cpu; // Integrated: worth trying only with memory to lend.
            }
        }

        // Windows on an ARM processor, also when Lucy herself runs emulated.
        internal static bool Arm
        {
            get
            {
                try { ushort process, machine; return Native.IsWow64Process2(new IntPtr(-1), out process, out machine) && machine == 0xAA64; }
                catch (Exception) { return false; } // Before Windows 10 1709.
            }
        }

        private static Hardware known;

        internal static Hardware Current { get { return known ?? (known = Read()); } }

        // Every reading is optional: a value Windows does not give leaves the careful choice.
        internal static Hardware Read()
        {
            var found = new Hardware { Threads = Environment.ProcessorCount };
            try
            {
                var memory = new Native.Memory { Length = (uint)Marshal.SizeOf(typeof(Native.Memory)) };
                if (Native.GlobalMemoryStatusEx(ref memory)) { found.RamGb = Gb(memory.Total); found.FreeRamGb = Gb(memory.Free); }
            }
            catch (Exception) { }
            try { found.Avx2 = Native.IsProcessorFeaturePresent(40); } catch (Exception) { }
            try { found.Cores = Math.Max(1, Physical()); } catch (Exception) { found.Cores = Math.Max(1, found.Threads / 2); }
            try { found.Adapters = Graphics(); } catch (Exception) { }
            return found;
        }

        private static double Gb(ulong bytes) { return bytes / 1073741824.0; }

        private static int Physical()
        {
            uint size = 0;
            Native.GetLogicalProcessorInformation(IntPtr.Zero, ref size);
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (!Native.GetLogicalProcessorInformation(buffer, ref size)) return Environment.ProcessorCount / 2;
                int each = Marshal.SizeOf(typeof(Native.Processor)), count = 0;
                for (int at = 0; at + each <= size; at += each)
                    if (((Native.Processor)Marshal.PtrToStructure(buffer + at, typeof(Native.Processor))).Relationship == 0) count++;
                return count;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static List<Adapter> Graphics()
        {
            var adapters = new List<Adapter>();
            var id = typeof(Native.IFactory).GUID;
            Native.IFactory factory;
            if (Native.CreateDXGIFactory1(ref id, out factory) != 0) return adapters;
            try
            {
                Native.IAdapter adapter;
                for (uint i = 0; i < 16 && factory.EnumAdapters1(i, out adapter) == 0; i++)
                    try
                    {
                        Native.Description about;
                        // 2: software adapter, such as Microsoft Basic Render Driver.
                        if (adapter.GetDesc1(out about) != 0 || (about.Flags & 2) != 0 || about.Vendor == 0x1414) continue; // 0x1414: Microsoft, no real card.
                        adapters.Add(new Adapter { Name = about.Name, Vendor = about.Vendor, DedicatedGb = Gb((ulong)about.Dedicated), SharedGb = Gb((ulong)about.Shared) });
                    }
                    finally { Marshal.ReleaseComObject(adapter); }
            }
            finally { Marshal.ReleaseComObject(factory); }
            return adapters;
        }

        public override string ToString()
        {
            return FormattableString.Invariant($"{Level}: {Cores} cores, {Threads} threads, {RamGb:F1} GB memory") + (Avx2 ? "" : ", no AVX2") +
                String.Concat(Adapters.Select(a => FormattableString.Invariant($"; {a.Name} {a.DedicatedGb:F1}+{a.SharedGb:F1} GB")));
        }

        private static class Native
        {
            [StructLayout(LayoutKind.Sequential)]
            internal struct Memory { internal uint Length, Load; internal ulong Total, Free, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended; }

            [StructLayout(LayoutKind.Sequential)]
            internal struct Processor { internal UIntPtr Mask; internal int Relationship; internal ulong Reserved1, Reserved2; }

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            internal struct Description
            {
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Name;
                internal uint Vendor, Device, SubSystem, Revision;
                internal UIntPtr Dedicated, System, Shared;
                internal long Luid;
                internal uint Flags;
            }

            // Only the last method of each is called; the others keep the order of the interface.
            [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            internal interface IFactory
            {
                void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
                void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
                [PreserveSig] int EnumAdapters1(uint index, out IAdapter adapter);
            }

            [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            internal interface IAdapter
            {
                void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
                void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
                [PreserveSig] int GetDesc1(out Description description);
            }

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GlobalMemoryStatusEx(ref Memory memory);

            [DllImport("kernel32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool IsProcessorFeaturePresent(uint feature);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint length);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool IsWow64Process2(IntPtr process, out ushort emulated, out ushort native);

            [DllImport("dxgi.dll")]
            internal static extern int CreateDXGIFactory1(ref Guid id, out IFactory factory);
        }
    }
}
