using System;
using System.IO;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Graphics.Printing.Workflow;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Tasks
{
    // Lab adapter: captures OXPS or PDF locally. Never submits to a physical queue.
    public sealed class VirtualPrinterBackgroundTask : IBackgroundTask
    {
        private BackgroundTaskDeferral taskDeferral;
        private const long MaxBytes = 100L * 1024 * 1024;

        public void Run(IBackgroundTaskInstance taskInstance)
        {
            taskDeferral = taskInstance.GetDeferral();
            try
            {
                var details = (PrintWorkflowVirtualPrinterTriggerDetails)taskInstance.TriggerDetails;
                var session = details.VirtualPrinterSession;
                session.VirtualPrinterDataAvailable += Capture;
                session.Start();
            }
            catch
            {
                taskDeferral.Complete();
                throw;
            }
        }

        private async void Capture(PrintWorkflowVirtualPrinterSession sender,
            PrintWorkflowVirtualPrinterDataAvailableEventArgs args)
        {
            var status = PrintWorkflowSubmittedStatus.Failed;
            StorageFolder staging = null;
            try
            {
                var content = args.SourceContent;
                var mime = content.ContentType;
                var extension = string.Equals(mime, "application/oxps", StringComparison.OrdinalIgnoreCase)
                    ? ".oxps" : string.Equals(mime, "application/pdf", StringComparison.OrdinalIgnoreCase)
                    ? ".pdf" : null;
                if (extension == null) throw new InvalidDataException("Unsupported PDL.");
                var root = await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                    "Captures", CreationCollisionOption.OpenIfExists);
                var id = Guid.NewGuid().ToString("N");
                staging = await root.CreateFolderAsync(id + ".partial", CreationCollisionOption.FailIfExists);
                var file = await staging.CreateFileAsync("document" + extension, CreationCollisionOption.FailIfExists);
                using (var source = content.GetInputStream().AsStreamForRead())
                using (var target = await file.OpenStreamForWriteAsync())
                {
                    var buffer = new byte[65536];
                    long size = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        size += read;
                        if (size > MaxBytes) throw new InvalidDataException("Capture exceeds 100 MiB.");
                        await target.WriteAsync(buffer, 0, read);
                    }
                    if (size == 0) throw new InvalidDataException("Empty capture.");
                    await target.FlushAsync();
                }
                var ticket = await staging.CreateFileAsync("print-ticket.xml");
                await FileIO.WriteTextAsync(ticket, args.GetJobPrintTicket().XmlNode.GetXml());
                var marker = await staging.CreateFileAsync("captured-utc.txt");
                await FileIO.WriteTextAsync(marker, DateTimeOffset.UtcNow.ToString("O"));
                await staging.RenameAsync(id + ".ready", NameCollisionOption.FailIfExists);
                staging = null;
                status = PrintWorkflowSubmittedStatus.Succeeded;
            }
            catch (Exception ex)
            {
                if (staging != null)
                {
                    try { await staging.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch { }
                }
                try
                {
                    var log = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                        "capture-errors.log", CreationCollisionOption.OpenIfExists);
                    await FileIO.AppendTextAsync(log, DateTimeOffset.UtcNow.ToString("O") +
                        " " + ex.GetType().Name + " HRESULT=" + ex.HResult + Environment.NewLine);
                }
                catch { }
            }
            finally
            {
                try { args.CompleteJob(status); }
                finally { taskDeferral.Complete(); }
            }
        }
    }
}
