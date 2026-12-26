namespace DocIndexPipeline.Infrastructure.Database;

public static class Ddl
{
    public const string Tables = """
        CREATE TABLE IF NOT EXISTS Batches (
            Id TEXT PRIMARY KEY,
            Status TEXT NOT NULL DEFAULT 'Pending',
            Total INTEGER NOT NULL,
            CreatedAt TEXT NOT NULL DEFAULT (datetime('now'))
        );
        CREATE TABLE IF NOT EXISTS Documents (
            Id TEXT PRIMARY KEY,
            ExternalKey TEXT NOT NULL UNIQUE,
            FileName TEXT NOT NULL,
            FileType TEXT NOT NULL,
            ContentHash TEXT NOT NULL,
            CurrentVersion INTEGER NOT NULL DEFAULT 1,
            Tags TEXT NULL,
            CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
            UpdatedAt TEXT NOT NULL DEFAULT (datetime('now'))
        );
        CREATE TABLE IF NOT EXISTS DocumentVersions (
            Id TEXT PRIMARY KEY,
            DocumentId TEXT NOT NULL REFERENCES Documents(Id) ON DELETE CASCADE,
            BatchId TEXT NOT NULL REFERENCES Batches(Id),
            Version INTEGER NOT NULL,
            StoragePath TEXT NOT NULL,
            ContentHash TEXT NOT NULL,
            Status TEXT NOT NULL DEFAULT 'Pending',
            Error TEXT NULL,
            ExtractedText TEXT NULL,
            PageCount INTEGER NULL,
            CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
            UNIQUE (DocumentId, Version)
        );
        CREATE INDEX IF NOT EXISTS IX_DocumentVersions_Hash ON DocumentVersions(ContentHash);
        """;

    public const string Portal = """
        CREATE TABLE IF NOT EXISTS AuditLog (
            Id INTEGER PRIMARY KEY,
            CriadoEm TEXT NOT NULL DEFAULT (datetime('now')),
            Acao TEXT NOT NULL,
            DocumentId TEXT NULL,
            VersionId TEXT NULL,
            Detalhe TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_AuditLog_Document ON AuditLog(DocumentId);
        CREATE TABLE IF NOT EXISTS WatchedFiles (Path TEXT PRIMARY KEY, State TEXT NOT NULL);
        """;

    /// <summary>Colunas acrescentadas a Documents em bancos já existentes.</summary>
    public static readonly (string Name, string Type)[] DocumentColumns =
    [
        ("Tipo", "TEXT NOT NULL DEFAULT 'outro'"), ("Numero", "TEXT NULL"), ("Ano", "INTEGER NULL"),
        ("DataDocumento", "TEXT NULL"), ("Origem", "TEXT NULL"), ("Nota", "TEXT NULL"),
    ];

    public const string FtsAndTriggers = """
        CREATE VIRTUAL TABLE IF NOT EXISTS DocumentFts USING fts5(
            VersionId   UNINDEXED,
            DocumentId  UNINDEXED,
            ExternalKey,
            FileName,
            Content,
            tokenize = 'porter'
        );
        CREATE TRIGGER IF NOT EXISTS TRG_DV_AI AFTER INSERT ON DocumentVersions BEGIN
            INSERT INTO DocumentFts (rowid, VersionId, DocumentId, ExternalKey, FileName, Content)
            SELECT NEW.rowid, NEW.Id, NEW.DocumentId, D.ExternalKey, D.FileName, COALESCE(NEW.ExtractedText, '')
            FROM Documents D WHERE D.Id = NEW.DocumentId;
        END;
        CREATE TRIGGER IF NOT EXISTS TRG_DV_AU AFTER UPDATE OF ExtractedText ON DocumentVersions BEGIN
            UPDATE DocumentFts SET
                Content     = COALESCE(NEW.ExtractedText, ''),
                ExternalKey = (SELECT ExternalKey FROM Documents WHERE Id = NEW.DocumentId),
                FileName    = (SELECT FileName    FROM Documents WHERE Id = NEW.DocumentId)
            WHERE rowid = NEW.rowid;
        END;
        CREATE TRIGGER IF NOT EXISTS TRG_DV_AD AFTER DELETE ON DocumentVersions BEGIN
            DELETE FROM DocumentFts WHERE rowid = OLD.rowid;
        END;
        """;
}
