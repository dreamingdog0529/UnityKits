using System;
using System.Collections.Generic;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    internal sealed class Mailbox
    {
        private readonly object _gate = new object();
        private readonly Queue<ControlMessage> _control = new Queue<ControlMessage>();
        private readonly Queue<ControlMessage> _postFence = new Queue<ControlMessage>();
        private readonly Queue<SourcePublicationMessage> _publications =
            new Queue<SourcePublicationMessage>();
        private readonly Queue<SubmissionMessage> _humanSubmissions =
            new Queue<SubmissionMessage>();
        private readonly Queue<SubmissionMessage> _submissions = new Queue<SubmissionMessage>();
        private readonly Dictionary<StateSourceKey, int> _pendingPerSource =
            new Dictionary<StateSourceKey, int>();
        private readonly KernelOptions _options;
        private int _publicationBytes;

        internal Mailbox(KernelOptions options)
        {
            this._options = options;
        }

        internal void EnqueueControl(ControlMessage message)
        {
            lock (_gate)
            {
                if (_control.Count >= _options.MailboxControlCapacity)
                {
                    throw new KernelFaultException(
                        "Control-lane overflow is a kernel fault; the class must be sized for the worst case."
                    );
                }

                _control.Enqueue(message);
            }
        }

        internal void EnqueuePostFence(ControlMessage message)
        {
            lock (_gate)
            {
                if (_postFence.Count >= _options.MailboxMaxOutstandingPostFenceOperations * 2)
                {
                    throw new KernelFaultException(
                        "Post-fence obligation overflow is a kernel fault; the bound tracks admitted work."
                    );
                }

                _postFence.Enqueue(message);
            }
        }

        internal AdapterSdk.PublicationAnswer EnqueuePublication(SourcePublicationMessage message)
        {
            lock (_gate)
            {
                _pendingPerSource.TryGetValue(message.Publication.Source, out var perSource);
                if (
                    _publications.Count >= _options.SourcePublicationCapacity
                    || _publicationBytes + message.ApproximateBytes
                        > _options.SourcePublicationAggregateBytes
                    || perSource >= _options.SourcePublicationPendingPerSource
                )
                {
                    return AdapterSdk.PublicationAnswer.Refused;
                }

                _publications.Enqueue(message);
                _publicationBytes += message.ApproximateBytes;
                _pendingPerSource[message.Publication.Source] = perSource + 1;
                return AdapterSdk.PublicationAnswer.Accepted;
            }
        }

        internal bool TryEnqueueSubmission(SubmissionMessage message)
        {
            lock (_gate)
            {
                if (
                    _humanSubmissions.Count + _submissions.Count
                    >= _options.MailboxMutationCapacity
                )
                {
                    return false;
                }

                if (message.HumanPriority)
                {
                    _humanSubmissions.Enqueue(message);
                }
                else
                {
                    _submissions.Enqueue(message);
                }

                return true;
            }
        }

        internal bool TryDequeueControl(out ControlMessage message)
        {
            lock (_gate)
            {
                if (_postFence.Count > 0)
                {
                    message = _postFence.Dequeue();
                    return true;
                }

                if (_control.Count > 0)
                {
                    message = _control.Dequeue();
                    return true;
                }

                message = null!;
                return false;
            }
        }

        internal bool TryDequeuePublication(out SourcePublicationMessage message)
        {
            lock (_gate)
            {
                if (_publications.Count > 0)
                {
                    message = _publications.Dequeue();
                    _publicationBytes -= message.ApproximateBytes;
                    var count = _pendingPerSource[message.Publication.Source] - 1;
                    if (count == 0)
                    {
                        _pendingPerSource.Remove(message.Publication.Source);
                    }
                    else
                    {
                        _pendingPerSource[message.Publication.Source] = count;
                    }

                    return true;
                }

                message = null!;
                return false;
            }
        }

        internal bool TryDequeueSubmission(out SubmissionMessage message)
        {
            lock (_gate)
            {
                if (_humanSubmissions.Count > 0)
                {
                    message = _humanSubmissions.Dequeue();
                    return true;
                }

                if (_submissions.Count > 0)
                {
                    message = _submissions.Dequeue();
                    return true;
                }

                message = null!;
                return false;
            }
        }

        internal void ReadDepths(
            out int controlDepth,
            out int publicationDepth,
            out int submissionDepth
        )
        {
            lock (_gate)
            {
                controlDepth = _control.Count + _postFence.Count;
                publicationDepth = _publications.Count;
                submissionDepth = _humanSubmissions.Count + _submissions.Count;
            }
        }

        internal int ControlDepth
        {
            get
            {
                lock (_gate)
                {
                    return _control.Count + _postFence.Count;
                }
            }
        }

        internal int PublicationDepth
        {
            get
            {
                lock (_gate)
                {
                    return _publications.Count;
                }
            }
        }

        internal int SubmissionDepth
        {
            get
            {
                lock (_gate)
                {
                    return _humanSubmissions.Count + _submissions.Count;
                }
            }
        }
    }
}
