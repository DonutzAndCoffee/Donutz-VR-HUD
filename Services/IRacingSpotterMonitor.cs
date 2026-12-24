using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace Donutz_VR_HUD.Services
{
    /// <summary>Reads CarLeftRight from iRacing's shared-memory telemetry. Poll and Dispose must be called on the same thread.</summary>
    internal sealed class IRacingSpotterMonitor : IDisposable
    {
        private const string DefaultMappingName = @"Local\IRSDKMemMapFileName";
        private const int HeaderSize = 112;
        private const int VarHeaderSize = 144;
        private const string VariableName = "CarLeftRight";
        private static readonly TimeSpan FreshnessTimeout = TimeSpan.FromMilliseconds(500);

        private readonly string _mappingName;
        private MemoryMappedFile? _mapping;
        private MemoryMappedViewAccessor? _view;
        private Layout? _layout;
        private int? _lastTick;
        private long _lastTickTime;
        private string? _lastStatus;

        public bool Left { get; private set; }
        public bool Right { get; private set; }
        public bool IsAvailable { get; private set; }

        public IRacingSpotterMonitor(string mappingName = DefaultMappingName) => _mappingName = mappingName;

        /// <summary>Updates the spotter state and returns true when either side changes.</summary>
        public bool Poll(Action<string> log)
        {
            ArgumentNullException.ThrowIfNull(log);
            var left = false;
            var right = false;
            var available = false;
            string? status = null;
            try
            {
                if (_view is null)
                {
                    _mapping = MemoryMappedFile.OpenExisting(_mappingName, MemoryMappedFileRights.Read);
                    _view = _mapping.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                }

                var result = ReadSnapshot(_view, ref _layout);
                if (result.State == SnapshotState.Disconnected)
                {
                    status = "iRacing spotter telemetry disconnected.";
                    CloseMapping();
                }
                else
                {
                    var now = Stopwatch.GetTimestamp();
                    if (result.State == SnapshotState.Valid && _lastTick != result.Tick)
                    {
                        _lastTick = result.Tick;
                        _lastTickTime = now;
                    }

                    if (_lastTick.HasValue && Stopwatch.GetElapsedTime(_lastTickTime, now) >= FreshnessTimeout)
                    {
                        status = "iRacing spotter telemetry is stale.";
                        CloseMapping(resetTick: false);
                    }
                    else if (result.State == SnapshotState.Busy)
                    {
                        status = _lastStatus;
                    }
                    else if (!TryMapValue(result.Value, out left, out right))
                    {
                        status = $"iRacing spotter telemetry has an invalid CarLeftRight value: {result.Value}.";
                    }
                    else
                    {
                        available = result.Value != 0;
                    }
                }
            }
            catch (FileNotFoundException)
            {
                status = "iRacing spotter telemetry disconnected.";
                CloseMapping();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                status = $"iRacing spotter telemetry unavailable: {ex.Message}";
                CloseMapping();
            }

            var changed = Left != left || Right != right;
            Left = left;
            Right = right;
            IsAvailable = available;
            if (status != _lastStatus)
            {
                if (status is not null) log(status);
                else if (_lastStatus is not null) log("iRacing spotter telemetry error cleared.");
                _lastStatus = status;
            }
            return changed;
        }

        public void Dispose()
        {
            CloseMapping();
            Left = false;
            Right = false;
            IsAvailable = false;
        }

        private void CloseMapping(bool resetTick = true)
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

        internal static bool TryMapValue(int value, out bool left, out bool right)
        {
            left = value == 2 || value == 4 || value == 5;
            right = value == 3 || value == 4 || value == 6;
            return value >= 0 && value <= 6;
        }

        // The signed difference handles the producer's 32-bit tick counter wrapping.
        internal static bool IsNewerTick(int candidate, int current) => unchecked(candidate - current) > 0;

        internal enum SnapshotState { Valid, Disconnected, Busy }
        internal readonly record struct Snapshot(SnapshotState State, int Tick = 0, int Value = 0);
        internal sealed record Layout(int Count, int Headers, int Buffers, int BufferLength, long VariableHeader, int VariableOffset);

        internal static Snapshot ReadSnapshot(MemoryMappedViewAccessor view, ref Layout? layout)
        {
            if (view.Capacity < HeaderSize) throw new InvalidDataException("Telemetry header is incomplete.");
            if ((view.ReadInt32(4) & 1) == 0) return new Snapshot(SnapshotState.Disconnected);
            if (view.ReadInt32(0) != 2) throw new InvalidDataException("Unsupported telemetry header version.");

            var count = view.ReadInt32(24);
            var headers = view.ReadInt32(28);
            var buffers = view.ReadInt32(32);
            var bufferLength = view.ReadInt32(36);
            if (count < 1 || count > 10000 || headers < HeaderSize ||
                (long)headers + (long)count * VarHeaderSize > view.Capacity ||
                buffers < 2 || buffers > 4 || bufferLength < sizeof(int))
                throw new InvalidDataException("Telemetry header has invalid offsets or counts.");

            if (layout is null || layout.Count != count || layout.Headers != headers ||
                layout.Buffers != buffers || layout.BufferLength != bufferLength || !VariableMatches(view, layout))
            {
                layout = null;
                for (var i = 0; i < count; i++)
                {
                    var variableHeader = (long)headers + (long)i * VarHeaderSize;
                    if (!NameMatches(view, variableHeader + 16)) continue;
                    var offset = view.ReadInt32(variableHeader + 4);
                    if (view.ReadInt32(variableHeader) != 2 || view.ReadInt32(variableHeader + 8) != 1 ||
                        offset < 0 || (long)offset + sizeof(int) > bufferLength)
                        throw new InvalidDataException("CarLeftRight has an invalid type, count, or offset.");
                    layout = new Layout(count, headers, buffers, bufferLength, variableHeader, offset);
                    break;
                }
                if (layout is null) throw new InvalidDataException("CarLeftRight is missing from telemetry.");
            }

            Span<int> ticks = stackalloc int[4];
            Span<int> offsets = stackalloc int[4];
            var best = 0;
            for (var i = 0; i < buffers; i++)
            {
                var bufferHeader = 48 + i * 16;
                ticks[i] = view.ReadInt32(bufferHeader);
                offsets[i] = view.ReadInt32(bufferHeader + 4);
                var end = (long)offsets[i] + bufferLength;
                if (offsets[i] < HeaderSize || end > view.Capacity ||
                    (offsets[i] < (long)headers + (long)count * VarHeaderSize && end > headers))
                    throw new InvalidDataException("Telemetry buffer has an invalid offset.");
                for (var j = 0; j < i; j++)
                    if (offsets[i] < (long)offsets[j] + bufferLength && end > offsets[j])
                        throw new InvalidDataException("Telemetry buffers overlap.");
                if (i > 0 && IsNewerTick(ticks[i], ticks[best])) best = i;
            }

            var value = view.ReadInt32((long)offsets[best] + layout.VariableOffset);
            for (var i = 0; i < buffers; i++)
            {
                var bufferHeader = 48 + i * 16;
                if (view.ReadInt32(bufferHeader) != ticks[i] || view.ReadInt32(bufferHeader + 4) != offsets[i])
                    return new Snapshot(SnapshotState.Busy);
            }
            if ((view.ReadInt32(4) & 1) == 0) return new Snapshot(SnapshotState.Disconnected);
            if (view.ReadInt32(0) != 2 || view.ReadInt32(24) != count || view.ReadInt32(28) != headers ||
                view.ReadInt32(32) != buffers || view.ReadInt32(36) != bufferLength || !VariableMatches(view, layout))
                return new Snapshot(SnapshotState.Busy);
            return new Snapshot(SnapshotState.Valid, ticks[best], value);
        }

        private static bool VariableMatches(MemoryMappedViewAccessor view, Layout layout) =>
            view.ReadInt32(layout.VariableHeader) == 2 &&
            view.ReadInt32(layout.VariableHeader + 4) == layout.VariableOffset &&
            view.ReadInt32(layout.VariableHeader + 8) == 1 && NameMatches(view, layout.VariableHeader + 16);

        private static bool NameMatches(MemoryMappedViewAccessor view, long offset)
        {
            for (var i = 0; i < VariableName.Length; i++)
                if (view.ReadByte(offset + i) != (byte)VariableName[i]) return false;
            return view.ReadByte(offset + VariableName.Length) == 0;
        }
    }
}
