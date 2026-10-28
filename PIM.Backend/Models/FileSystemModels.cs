namespace PIMExplorer.Models;

public record FileItemDto(
    string Name,
    string Path,
    string RelativePath,
    bool IsDirectory,
    string Extension,
    long? SizeBytes,
    string FormattedSize,
    DateTime DateModified,
    DateTime DateCreated,
    bool IsHidden,
    bool IsArchived = false,
    bool IsAdminOnly = false
);

public record DirectoryListResult(
    string CurrentPath,
    string RelativePath,
    string? ParentPath,
    string? RelativeParentPath,
    List<FileItemDto> Items,
    int TotalFiles,
    int TotalDirectories,
    string TotalSizeFormatted
);

public record QuickLocation(
    string Name,
    string Path,
    string Icon
);

public record FileMetadataDto(
    string Name,
    string Path,
    string Extension,
    long SizeBytes,
    string FormattedSize,
    DateTime DateCreated,
    DateTime DateModified,
    DateTime DateAccessed,
    string Attributes,
    string MimeType,
    string HashSha256,
    int? LineCount,
    string PreviewKind,
    Dictionary<string, string> ExtraInfo,
    string? OracleDescriptionHtml
);

public record ProductSearchResultDto(
    string Ntwr,
    string Name,
    string Producer,
    string IndexCode,
    string RelativePath,
    bool FolderExists,
    string ProducerPath = ""
)
{
    public string Path => RelativePath;
}

public record CatalogRecord(
    string Producer,
    string Product,
    string FileName,
    bool IsArchived,
    bool IsAdminOnly,
    string Address = ""
);

public record CatalogStatusDto(
    int TotalRecords,
    DateTime? LastRefreshedUtc,
    bool IsRefreshing,
    string? LastError
);
