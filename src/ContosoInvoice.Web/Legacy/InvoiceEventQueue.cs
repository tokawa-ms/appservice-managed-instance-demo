using System;
using System.Collections.Generic;
using System.Configuration;
using System.Messaging;
using System.Web.Script.Serialization;

namespace ContosoInvoice.Web.Legacy
{
    public sealed class QueuedMessageInfo
    {
        public string Label { get; set; }
        public DateTime ArrivedTime { get; set; }
        public string Body { get; set; }
    }

    public sealed class QueueSnapshot
    {
        public string Path { get; set; }
        public bool Exists { get; set; }
        public int MessageCount { get; set; }
        public IList<QueuedMessageInfo> Recent { get; set; }
    }

    /// <summary>
    /// 請求書の発行は MSMQ のプライベート キューで基幹システム (夜間バッチ) に通知している。
    /// </summary>
    public sealed class InvoiceEventQueue
    {
        public InvoiceEventQueue()
            : this(ConfigurationManager.AppSettings["Invoice:QueuePath"] ?? @".\private$\contoso-invoice-events")
        {
        }

        public InvoiceEventQueue(string path)
        {
            Path = path;
        }

        public string Path { get; private set; }

        public void Publish(InvoiceRecord record)
        {
            var body = new JavaScriptSerializer().Serialize(new
            {
                type = "InvoiceIssued",
                invoiceNumber = record.InvoiceNumber,
                customer = record.CustomerName,
                total = record.TotalAmount,
                pdf = record.Month + "/" + record.PdfFileName,
                issuedBy = record.IssuedBy,
                issuedAt = record.IssuedAt,
            });

            using (var queue = new MessageQueue(Path, QueueAccessMode.Send))
            using (var message = new Message(body, new XmlMessageFormatter(new[] { typeof(string) })))
            {
                message.Label = record.InvoiceNumber;
                message.Recoverable = true;
                queue.Send(message);
            }
        }

        public QueueSnapshot Describe(int recentCount)
        {
            var snapshot = new QueueSnapshot { Path = Path, Recent = new List<QueuedMessageInfo>() };

            // MSMQ が入っていない環境では、ここで MessageQueueException が発生する
            snapshot.Exists = MessageQueue.Exists(Path);
            if (!snapshot.Exists)
            {
                return snapshot;
            }

            var recent = new Queue<QueuedMessageInfo>();
            using (var queue = new MessageQueue(Path, QueueAccessMode.Peek))
            {
                queue.MessageReadPropertyFilter.ArrivedTime = true;
                queue.MessageReadPropertyFilter.Label = true;
                queue.MessageReadPropertyFilter.Body = true;
                queue.Formatter = new XmlMessageFormatter(new[] { typeof(string) });

                using (var enumerator = queue.GetMessageEnumerator2())
                {
                    while (enumerator.MoveNext())
                    {
                        snapshot.MessageCount++;
                        var message = enumerator.Current;
                        recent.Enqueue(new QueuedMessageInfo
                        {
                            Label = message.Label,
                            ArrivedTime = message.ArrivedTime,
                            Body = TryReadBody(message),
                        });
                        if (recent.Count > recentCount)
                        {
                            recent.Dequeue();
                        }
                    }
                }
            }

            var list = new List<QueuedMessageInfo>(recent);
            list.Reverse();
            snapshot.Recent = list;
            return snapshot;
        }

        private static string TryReadBody(Message message)
        {
            try
            {
                return message.Body as string;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }
}
