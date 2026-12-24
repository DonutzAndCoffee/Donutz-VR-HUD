using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace Donutz_VR_HUD.Services
{
    /// <summary>Reads the driver's cockpit state from iRacing's live telemetry mapping.</summary>
    internal sealed class IRacingCockpitMonitor
    {
        private const string MappingName = @"Local\IRSDKMemMapFileName";
        private const int VarHeaderSize = 144;
        private readonly string _mappingName;
        private int? _lastTick;
        private long _lastTickTime;
        private string? _lastError;

        public bool IsInCar { get; private set; }

        public IRacingCockpitMonitor(string mappingName = MappingName) => _mappingName = mappingName;

        public void Reset()
        {
            IsInCar = false;
            _lastTick = null;
            _lastTickTime = 0;
        }

        public bool Poll(Action<string> log)
        {
            var inCar = false;
            string? error = null;
            try
            {
                using var map = MemoryMappedFile.OpenExisting(_mappingName, MemoryMappedFileRights.Read);
                using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                var result = ReadSnapshot(view);
                if (result.HasValue)
                {
                    var (tick, value) = result.Value;
                    if (_lastTick != tick)
                    {
                        _lastTick = tick;
                        _lastTickTime = Stopwatch.GetTimestamp();
                    }
                    inCar = _lastTickTime != 0 && Stopwatch.GetElapsedTime(_lastTickTime) < TimeSpan.FromSeconds(2) && value;
                }
                else
                {
                    _lastTick = null;
                    _lastTickTime = 0;
                }
            }
            catch (FileNotFoundException)
            {
                _lastTick = null;
                _lastTickTime = 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                _lastTick = null;
                _lastTickTime = 0;
                error = ex.Message;
            }

            if (error != _lastError)
            {
                if (error is not null) log($"iRacing cockpit telemetry unavailable: {error}");
                else if (_lastError is not null) log("iRacing cockpit telemetry error cleared.");
                _lastError = error;
            }

            var changed = IsInCar != inCar;
            IsInCar = inCar;
            return changed;
        }

        internal static (int Tick, bool InCar)? ReadSnapshot(MemoryMappedViewAccessor view)
        {
            if (view.Capacity < 112) throw new InvalidDataException("Telemetry header is incomplete.");
            if (view.ReadInt32(0) < 1 || (view.ReadInt32(4) & 1) == 0) return null;
            var count = view.ReadInt32(24);
            var headers = view.ReadInt32(28);
            var buffers = view.ReadInt32(32);
            var bufferLength = view.ReadInt32(36);
            if (count < 0 || count > 10000 || headers < 0 || (long)headers + (long)count * VarHeaderSize > view.Capacity ||
                buffers < 1 || buffers > 4 || bufferLength < 1)
                throw new InvalidDataException("Telemetry header has invalid offsets or counts.");

            var variableOffset = -1;
            var name = new byte[32];
            for (var i = 0; i < count; i++)
            {
                var header = (long)headers + i * VarHeaderSize;
                view.ReadArray(header + 16, name, 0, name.Length);
                var end = Array.IndexOf(name, (byte)0);
                if (Encoding.ASCII.GetString(name, 0, end < 0 ? name.Length : end) != "IsOnTrackCar") continue;
                if (view.ReadInt32(header) != 1 || view.ReadInt32(header + 8) != 1)
                    throw new InvalidDataException("IsOnTrackCar has an unexpected telemetry type.");
                variableOffset = view.ReadInt32(header + 4);
                break;
            }
            if (variableOffset < 0 || variableOffset >= bufferLength)
                throw new InvalidDataException("IsOnTrackCar is missing or has an invalid offset.");

            var best = -1;
            var bestTick = int.MinValue;
            for (var i = 0; i < buffers; i++)
            {
                var tick = view.ReadInt32(48 + i * 16);
                if (best < 0 || unchecked(tick - bestTick) > 0) { best = i; bestTick = tick; }
            }
            var bufferHeader = 48 + best * 16;
            var bufferOffset = view.ReadInt32(bufferHeader + 4);
            if (bufferOffset < 0 || (long)bufferOffset + bufferLength > view.Capacity)
                throw new InvalidDataException("Telemetry buffer has an invalid offset.");
            var value = view.ReadByte((long)bufferOffset + variableOffset) != 0;
            if (view.ReadInt32(bufferHeader) != bestTick) return null;
            return (bestTick, value);
        }
    }
}
