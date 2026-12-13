using System.Runtime.InteropServices;
using Inventor;
using SEM.Projects.Documents;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Zapis izdaje prek Inventorja (04b). Uporablja samo dokumentirane metode:
/// <c>Document.SaveAs(FileName, SaveCopyAs: true)</c> – kopija, odprti dokument ostane razvojni;
/// <c>Documents.Open(…, OpenVisible: false)</c>, <c>PropertySet.Add</c>, <c>Document.Save</c>, <c>Document.Close(SkipSave)</c>;
/// <c>FileDescriptor.ReplaceReference</c> – risba v pomnilniku preusmerjena na knjižnični model, shranjena kot kopija,
/// razvojna risba se zapre brez shranjevanja.
/// </summary>
internal sealed class InventorReleaseWriter(global::Inventor.Application inventor, Document sourceModel) : IReleaseCadWriter
{
    private const string DesignTracking = "Design Tracking Properties";
    private const string Summary = "Inventor Summary Information";
    private const string Custom = "Inventor User Defined Properties";

    public void Write(ReleaseCadJob job)
    {
        var silent = inventor.SilentOperation;
        inventor.SilentOperation = true;
        try
        {
            // 1. Model: kopija v knjižnico, iProperties samo v kopiji.
            sourceModel.SaveAs(job.TargetModel, true);
            var copy = inventor.Documents.Open(job.TargetModel, false);
            try
            {
                SetReleaseProperties(copy, job);
                copy.Save();
            }
            finally { copy.Close(true); }

            // 2. Risba: preusmeritev na knjižnični model, shranjena kot kopija; razvojna risba se ne shrani.
            if (job.SourceDrawing is not null && job.TargetDrawing is not null)
            {
                var drawing = inventor.Documents.Open(job.SourceDrawing, false);
                try
                {
                    var replaced = 0;
                    foreach (DocumentDescriptor dd in drawing.ReferencedDocumentDescriptors)
                    {
                        var fd = dd.ReferencedFileDescriptor;
                        if (string.Equals(fd.FullFileName, job.SourceModel, StringComparison.OrdinalIgnoreCase))
                        {
                            fd.ReplaceReference(job.TargetModel);
                            replaced++;
                        }
                    }
                    if (replaced == 0)
                        throw new InvalidOperationException($"Risba {System.IO.Path.GetFileName(job.SourceDrawing)} se ne sklicuje na {System.IO.Path.GetFileName(job.SourceModel)}.");
                    SetReleaseProperties(drawing, job);
                    drawing.SaveAs(job.TargetDrawing, true);
                }
                finally { drawing.Close(true); }
            }
        }
        finally
        {
            inventor.SilentOperation = silent;
        }
    }

    // Design Tracking PropId (PropertiesForDesignTrackingPropertiesEnum v interop).
    private const int CheckedBy = 10, DateChecked = 11, EngrApprovedBy = 12, DateEngrApproved = 13;
    private const int UserStatus = 17, MfgApprovedBy = 34, DateMfgApproved = 35, DesignStatus = 40;

    /// <summary>
    /// Design State: DesignStatusEnum ni v interop knjižnici; vrednosti iz dokumentacije iLogic
    /// (iProperties.Value("Status", "Design State")): 1 = Work In Progress, 2 = Pending, 3 = Released.
    /// Po zapisu se vrednost prebere nazaj in preveri.
    /// </summary>
    private const int ReleasedDesignStatus = 3;

    private static void SetReleaseProperties(Document doc, ReleaseCadJob job)
    {
        var tracking = doc.PropertySets[DesignTracking];
        tracking.ItemByPropId[UserStatus].Value = "Released";
        tracking.ItemByPropId[CheckedBy].Value = job.CheckedBy;
        tracking.ItemByPropId[DateChecked].Value = job.ReleaseDate;
        tracking.ItemByPropId[EngrApprovedBy].Value = job.EngApprovedBy;
        tracking.ItemByPropId[DateEngrApproved].Value = job.ReleaseDate;
        tracking.ItemByPropId[MfgApprovedBy].Value = job.MfgApprovedBy;
        tracking.ItemByPropId[DateMfgApproved].Value = job.ReleaseDate;
        tracking.ItemByPropId[DesignStatus].Value = ReleasedDesignStatus;
        if (Convert.ToInt32(tracking.ItemByPropId[DesignStatus].Value) != ReleasedDesignStatus)
            throw new InvalidOperationException("Design State ni bilo mogoče nastaviti na Released.");

        Set(doc, DesignTracking, "Part Number", job.ErpNumber, add: false);
        Set(doc, Summary, "Revision Number", "1", add: false);
        Set(doc, Custom, "ERP_koda", job.ErpNumber, add: true);
        Set(doc, Custom, "Razvojna_stevilka", job.DevelopmentNumber, add: true);
    }

    private static void Set(Document doc, string set, string name, string value, bool add)
    {
        var ps = doc.PropertySets[set];
        try
        {
            ps[name].Value = value;
        }
        catch (COMException) when (add)
        {
            ps.Add(value, name);
        }
    }
}
