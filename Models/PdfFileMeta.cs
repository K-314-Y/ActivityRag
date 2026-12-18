namespace ActivityRag;

public class PdfFileMetaData
{
    public string FileName {get; set;} = "";

    public long FileSize {get; set;}

    public DateTime LastModifiedUtc {get; set;}

    public string FileHash {get; set;} = "";
}