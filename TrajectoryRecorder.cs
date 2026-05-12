using System;
using UnityEngine;

namespace CrunchyRagdoll
{
    /// <summary>
    /// Immutable per-body physics snapshot used by the Phase B ragdoll stepper.
    /// It captures the full Rigidbody state needed to restore a ragdoll atomically:
    /// position, rotation, linear velocity, and angular velocity.
    /// </summary>
    public readonly struct RigidbodySnapshot
    {
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly Vector3 Velocity;
        public readonly Vector3 AngularVelocity;

        public RigidbodySnapshot(Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 angularVelocity)
        {
            Position = position;
            Rotation = rotation;
            Velocity = velocity;
            AngularVelocity = angularVelocity;
        }

        public RigidbodySnapshot(Rigidbody rb)
        {
            Position = rb.position;
            Rotation = rb.rotation;
            Velocity = rb.velocity;
            AngularVelocity = rb.angularVelocity;
        }

        public void ApplyTo(Rigidbody rb)
        {
            if (rb == null) return;

            // Restore the full dynamic state in one go. This is the Phase B
            // requirement: physics sees a consistent joint configuration, not a
            // transform-only write-back.
            rb.position = Position;
            rb.rotation = Rotation;
            rb.velocity = Velocity;
            rb.angularVelocity = AngularVelocity;
        }
    }

    /// <summary>
    /// A single fixed-timestep ragdoll frame containing a snapshot for each body.
    /// The frame is preallocated and reused by TrajectoryRecorder to avoid
    /// per-step garbage.
    /// </summary>
    public sealed class RigidbodySnapshotFrame


    {

        private readonly RigidbodySnapshot[] _snapshots;

        public float Time { get; private set; }
        public int Count => _snapshots.Length;

        public void ApplyToTransforms(Transform[] bones)
{
    int count = Mathf.Min(bones.Length, _snapshots.Length);

    for (int i = 0; i < count; i++)
    {
        var bone = bones[i];
        if (bone == null) continue;

        bone.position = _snapshots[i].Position;
        bone.rotation = _snapshots[i].Rotation;
    }
}


        public RigidbodySnapshotFrame(int bodyCount)
        {
            if (bodyCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(bodyCount), "bodyCount must be positive");

            _snapshots = new RigidbodySnapshot[bodyCount];
        }

        public RigidbodySnapshot this[int index] => _snapshots[index];

        public void CaptureFrom(Rigidbody[] bodies, float time)
        {
            if (bodies == null)
                throw new ArgumentNullException(nameof(bodies));
            if (bodies.Length != _snapshots.Length)
                throw new ArgumentException("Body array length does not match frame layout.", nameof(bodies));

            Time = time;
            for (int i = 0; i < bodies.Length; i++)
            {
                Rigidbody rb = bodies[i];
                _snapshots[i] = rb != null ? new RigidbodySnapshot(rb) : default;
            }
        }

        public void CopyFrom(RigidbodySnapshotFrame other)
        {
            if (other == null)
                throw new ArgumentNullException(nameof(other));
            if (other._snapshots.Length != _snapshots.Length)
                throw new ArgumentException("Frame layouts do not match.", nameof(other));

            Time = other.Time;
            Array.Copy(other._snapshots, _snapshots, _snapshots.Length);
        }

        public RigidbodySnapshotFrame Clone()
        {
            var clone = new RigidbodySnapshotFrame(_snapshots.Length);
            clone.CopyFrom(this);
            return clone;
        }

        public void ApplyTo(Rigidbody[] bodies)
        {
            if (bodies == null)
                throw new ArgumentNullException(nameof(bodies));
            if (bodies.Length != _snapshots.Length)
                throw new ArgumentException("Body array length does not match frame layout.", nameof(bodies));

            for (int i = 0; i < bodies.Length; i++)
            {
                Rigidbody rb = bodies[i];
                if (rb == null) continue;
                _snapshots[i].ApplyTo(rb);
            }
        }

        public int FindIndex(Rigidbody rb)
        {
            if (rb == null) return -1;
            // Identity comparison is enough here; the stepper owns the body array.
            return -1;
        }
    }

    /// <summary>
    /// Rolling fixed-timestep buffer for ragdoll trajectory capture.
    /// Each slot is preallocated and reused in a circular buffer.
    /// </summary>
    public sealed class TrajectoryRecorder
    {
        private readonly RigidbodySnapshotFrame[] _frames;
        private int _head;

        public int Capacity => _frames.Length;
        public int Count { get; private set; }

        public TrajectoryRecorder(int capacity, int bodyCount)
        {
            if (capacity < 2)
                throw new ArgumentOutOfRangeException(nameof(capacity), "capacity must be at least 2");
            if (bodyCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(bodyCount), "bodyCount must be positive");

            _frames = new RigidbodySnapshotFrame[capacity];
            for (int i = 0; i < capacity; i++)
                _frames[i] = new RigidbodySnapshotFrame(bodyCount);
        }

        public RigidbodySnapshotFrame Capture(Rigidbody[] bodies, float time)
        {
            if (bodies == null)
                throw new ArgumentNullException(nameof(bodies));
            if (bodies.Length != _frames[0].Count)
                throw new ArgumentException("Body array length does not match recorder layout.", nameof(bodies));

            var frame = _frames[_head];
            frame.CaptureFrom(bodies, time);

            _head = (_head + 1) % _frames.Length;
            if (Count < _frames.Length)
                Count++;

            return frame;
        }

        public RigidbodySnapshotFrame LatestFrame
        {
            get
            {
                if (Count == 0)
                    return null;

                int latest = (_head - 1 + _frames.Length) % _frames.Length;
                return _frames[latest];
            }
        }
    }
}
