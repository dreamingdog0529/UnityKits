using System;

namespace UnityKits.SignalRouter.Sessions
{
    public static class TimelineRecordKinds
    {
        public const string WaitPoll = "WaitPoll";

        public const string Gap = "TimelineGap";
    }

    public sealed class TimelineRecord
    {
        private TimelineRecord(string kind, OperationId operation, RecordedPredicateDescriptor predicate, long revision, long droppedCount)
        {
            Kind = kind;
            Operation = operation;
            Predicate = predicate;
            Revision = revision;
            DroppedCount = droppedCount;
        }

        public string Kind { get; }

        public OperationId Operation { get; }

        public RecordedPredicateDescriptor Predicate { get; }

        public long Revision { get; }

        public long DroppedCount { get; }

        public static TimelineRecord WaitPoll(OperationId operation, RecordedPredicateDescriptor predicate, long revision)
        {
            if (operation.IsDefault)
            {
                throw new ArgumentException("A wait poll requires a non-default operation.", nameof(operation));
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException("A wait poll requires a non-default predicate descriptor.", nameof(predicate));
            }

            return new TimelineRecord(TimelineRecordKinds.WaitPoll, operation, predicate, revision, droppedCount: 0);
        }

        public static TimelineRecord Gap(long droppedCount)
        {
            if (droppedCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(droppedCount), "A gap marks at least one dropped event.");
            }

            return new TimelineRecord(TimelineRecordKinds.Gap, default, default, 0, droppedCount);
        }
    }
}
