using System;
using System.Text.RegularExpressions;

namespace FleetSurvival.Core
{
    public readonly struct DefinitionId : IEquatable<DefinitionId>
    {
        private static readonly Regex Format = new(@"\A[a-z][a-z0-9]*(?:[._-][a-z0-9]+)*\z",
            RegexOptions.CultureInvariant);

        public string Value { get; }
        public bool IsValid => Value != null;

        public DefinitionId(string value)
        {
            if (value == null || !Format.IsMatch(value))
                throw new ArgumentException("Expected a stable lowercase definition ID.", nameof(value));

            Value = value;
        }

        internal void RequireValid(string parameterName)
        {
            if (!IsValid)
                throw new ArgumentException("Expected a valid definition ID.", parameterName);
        }

        public bool Equals(DefinitionId other) => StringComparer.Ordinal.Equals(Value, other.Value);
        public override bool Equals(object obj) => obj is DefinitionId other && Equals(other);
        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value ?? string.Empty;
        public static bool operator ==(DefinitionId left, DefinitionId right) => left.Equals(right);
        public static bool operator !=(DefinitionId left, DefinitionId right) => !left.Equals(right);
    }

    public readonly struct InstanceId : IEquatable<InstanceId>
    {
        public long Value { get; }
        public bool IsValid => Value > 0;

        public InstanceId(long value)
        {
            if (value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), "Instance IDs must be positive.");

            Value = value;
        }

        internal void RequireValid(string parameterName)
        {
            if (!IsValid)
                throw new ArgumentException("Expected a valid instance ID.", parameterName);
        }

        public bool Equals(InstanceId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is InstanceId other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public static bool operator ==(InstanceId left, InstanceId right) => left.Equals(right);
        public static bool operator !=(InstanceId left, InstanceId right) => !left.Equals(right);
    }

    /// <summary>Owns the ID sequence for a single run. All values through the high-water mark are reserved.</summary>
    public sealed class RunInstanceIds
    {
        public long LastReserved { get; private set; }

        public RunInstanceIds(long lastReserved = 0)
        {
            if (lastReserved < 0)
                throw new ArgumentOutOfRangeException(nameof(lastReserved));

            LastReserved = lastReserved;
        }

        public InstanceId Issue()
        {
            var id = new InstanceId(checked(LastReserved + 1));
            Register(id);
            return id;
        }

        public void Register(InstanceId id)
        {
            id.RequireValid(nameof(id));
            if (id.Value <= LastReserved)
                throw new InvalidOperationException("The instance ID is already reserved for this run.");

            LastReserved = id.Value;
        }
    }
}
