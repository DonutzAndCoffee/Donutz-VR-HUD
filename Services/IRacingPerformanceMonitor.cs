using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace Donutz_VR_HUD.Services
{
    internal sealed class IRacingPerformanceMonitor : IDisposable
    {
        private const string DefaultMappingName = @"Local\IRSDKMemMapFileName";
        private const int HeaderSize = 112;
        private const int VarHeaderSize = 144;
        private static readonly string[] Names = ["CpuUsageFG", "CpuUsageBG", "GpuUsage"];
        private readonly string _mappingName;
        private MemoryMappedFile? _mapping;
        private MemoryMappedViewAccessor? _view;
        private Layout? _layout;
        private int? _lastTick;
        private long _lastTickTime;
        private string? _lastError;

        internal readonly record struct Sample(float Foreground, float Background, float Gpu);
        internal sealed record Layout(int Count, int Headers, int Buffers, int BufferLength, long[] HeadersByVariable, int[] Offsets);
        internal enum SnapshotState { Valid, Disconnected, Busy }
        internal readonly record struct Snapshot(SnapshotState State, int Tick = 0, Sample Sample = default);

        public IRacingPerformanceMonitor(string mappingName = DefaultMappingName) => _mappingName = mappingName;

        public Sample? Poll(Action<string> log)
        {
            Sample? result = null;
            string? error = null;
            try
            {
                if (_view is null)
                {
                    _mapping = MemoryMappedFile.OpenExisting(_mappingName, MemoryMappedFileRights.Read);
                    _view = _mapping.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                }
                var snapshot = ReadSnapshot(_view, ref _layout);
                if (snapshot.State == SnapshotState.Disconnected)
                {
                    Close();
                }
                else
                {
                    if (snapshot.State == SnapshotState.Valid && snapshot.Tick != _lastTick)
                    {
                        _lastTick = snapshot.Tick;
                        _lastTickTime = Stopwatch.GetTimestamp();
                    }
                    if (_lastTickTime != 0 && Stopwatch.GetElapsedTime(_lastTickTime) >= TimeSpan.FromSeconds(2))
                    {
                        Close(resetTick: false);
                    }
                    else if (snapshot.State == SnapshotState.Valid && _lastTickTime != 0)
                    {
                        result = snapshot.Sample;
                    }
                }
            }
            catch (FileNotFoundException)
            {
                Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                error = ex.Message;
                Close();
            }
            if (error != _lastError)
            {
                if (error is not null) log($"iRacing performance telemetry unavailable: {error}");
                else if (_lastError is not null) log("iRacing performance telemetry error cleared.");
                _lastError = error;
            }
            return result;
        }

        internal static Snapshot ReadSnapshot(MemoryMappedViewAccessor view, ref Layout? layout)
        {
            if (view.Capacity < HeaderSize) throw new InvalidDataException("Telemetry header is incomplete.");
            if ((view.ReadInt32(4) & 1) == 0) return new Snapshot(SnapshotState.Disconnected);
            if (view.ReadInt32(0) != 2) throw new InvalidDataException("Unsupported telemetry header version.");
            int count = view.ReadInt32(24), headers = view.ReadInt32(28), buffers = view.ReadInt32(32), length = view.ReadInt32(36);
            if (count < 1 || count > 10000 || headers < HeaderSize || (long)headers + (long)count * VarHeaderSize > view.Capacity ||
                buffers < 2 || buffers > 4 || length < sizeof(float))
                throw new InvalidDataException("Telemetry header has invalid offsets or counts.");

            if (layout is null || layout.Count != count || layout.Headers != headers || layout.Buffers != buffers ||
                layout.BufferLength != length || !VariablesMatch(view, layout))
            {
                var locations = new long[Names.Length];
                var offsets = new int[Names.Length];
                Array.Fill(locations, -1);
                var bytes = new byte[32];
                for (int i = 0; i < count; i++)
                {
                    long header = (long)headers + (long)i * VarHeaderSize;
                    view.ReadArray(header + 16, bytes, 0, bytes.Length);
                    int end = Array.IndexOf(bytes, (byte)0);
                    string name = Encoding.ASCII.GetString(bytes, 0, end < 0 ? bytes.Length : end);
                    int index = Array.IndexOf(Names, name);
                    if (index < 0) continue;
                    int offset = view.ReadInt32(header + 4);
                    if (locations[index] != -1 || view.ReadInt32(header) != 4 || view.ReadInt32(header + 8) != 1 ||
                        offset < 0 || (long)offset + sizeof(float) > length)
                        throw new InvalidDataException($"{name} has an invalid type, count, or offset.");
                    locations[index] = header;
                    offsets[index] = offset;
                }
                if (locations.Any(location => location < 0)) throw new InvalidDataException("iRacing performance variables are missing.");
                layout = new Layout(count, headers, buffers, length, locations, offsets);
            }

            Span<int> ticks = stackalloc int[4];
            Span<int> positions = stackalloc int[4];
            int best = 0;
            for (int i = 0; i < buffers; i++)
            {
                int bh = 48 + i * 16;
                ticks[i] = view.ReadInt32(bh);
                positions[i] = view.ReadInt32(bh + 4);
                long end = (long)positions[i] + length;
                if (positions[i] < HeaderSize || end > view.Capacity ||
                    (positions[i] < (long)headers + (long)count * VarHeaderSize && end > headers))
                    throw new InvalidDataException("Telemetry buffer has an invalid offset.");
                for (int j = 0; j < i; j++)
                    if (positions[i] < (long)positions[j] + length && end > positions[j])
                        throw new InvalidDataException("Telemetry buffers overlap.");
                if (i > 0 && unchecked(ticks[i] - ticks[best]) > 0) best = i;
            }
            var sample = new Sample(view.ReadSingle((long)positions[best] + layout.Offsets[0]),
                view.ReadSingle((long)positions[best] + layout.Offsets[1]), view.ReadSingle((long)positions[best] + layout.Offsets[2]));
            for (int i = 0; i < buffers; i++)
            {
                int bh = 48 + i * 16;
                if (view.ReadInt32(bh) != ticks[i] || view.ReadInt32(bh + 4) != positions[i]) return new Snapshot(SnapshotState.Busy);
            }
            if ((view.ReadInt32(4) & 1) == 0) return new Snapshot(SnapshotState.Disconnected);
            if (view.ReadInt32(0) != 2 || view.ReadInt32(24) != count || view.ReadInt32(28) != headers ||
                view.ReadInt32(32) != buffers || view.ReadInt32(36) != length || !VariablesMatch(view, layout))
                return new Snapshot(SnapshotState.Busy);
            if (!float.IsFinite(sample.Foreground) || !float.IsFinite(sample.Background) || !float.IsFinite(sample.Gpu) ||
                sample.Foreground < 0 || sample.Background < 0 || sample.Gpu < 0)
                throw new InvalidDataException("iRacing performance values are invalid.");
            return new Snapshot(SnapshotState.Valid, ticks[best], sample);
        }

        private static bool VariablesMatch(MemoryMappedViewAccessor view, Layout layout)
        {
            for (int i = 0; i < Names.Length; i++)
            {
                long h = layout.HeadersByVariable[i];
                if (view.ReadInt32(h) != 4 || view.ReadInt32(h + 4) != layout.Offsets[i] || view.ReadInt32(h + 8) != 1) return false;
                for (int j = 0; j < Names[i].Length; j++) if (view.ReadByte(h + 16 + j) != (byte)Names[i][j]) return false;
                if (view.ReadByte(h + 16 + Names[i].Length) != 0) return false;
            }
            return true;
        }

        private void Close(bool resetTick = true)
        {
            _view?.Dispose();
            _mapping?.Dispose();
            _view = null;
            _mapping = null;
            _layout = null;
            if (resetTick)
            {
                _lastTick = null;
                _lastTickTime = 0;
            }
        }

        public void Dispose() => Close();
    }
}
