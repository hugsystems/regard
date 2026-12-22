using Microsoft.Data.Sqlite;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Core.Data;

/// <summary>
/// Owns one data folder: <c>regard.db</c> plus <c>attachments\</c>. Opens connections (foreign keys on, WAL)
/// and migrates the schema via <c>PRAGMA user_version</c>.
/// </summary>
public sealed class RegardDatabase
{
    public const string DatabaseFileName = "regard.db";

    public string DataDir { get; }
    public string DatabasePath { get; }
    public string AttachmentsDir { get; }

    private RegardDatabase(string dataDir)
    {
        DataDir = dataDir;
        DatabasePath = Path.Combine(dataDir, DatabaseFileName);
        AttachmentsDir = Path.Combine(dataDir, "attachments");
    }

    /// <summary>Highest schema version this build knows.</summary>
    public static int CurrentSchemaVersion => Migrations.Length;

    /// <summary>Migration list; index 0 upgrades version 0 to 1, and so on. Append only, never edit.</summary>
    private static readonly string[] Migrations =
    {
        // 1: initial schema
        """
        CREATE TABLE status(
          code TEXT PRIMARY KEY, label TEXT NOT NULL, color TEXT NOT NULL, sort INTEGER NOT NULL DEFAULT 0);
        INSERT INTO status(code,label,color,sort) VALUES
          ('CUS','Customer','#1F6FD1',1),
          ('PRO','Prospect','#00838F',2),
          ('SUP','Supplier','#B45F06',3),
          ('PAR','Partner','#2E7D32',4),
          ('OTH','Other','#546E7A',5);

        CREATE TABLE contact(
          id INTEGER PRIMARY KEY,
          kind TEXT NOT NULL DEFAULT 'person',
          salutation TEXT, title TEXT, first_name TEXT, last_name TEXT, company TEXT,
          job_title TEXT, department TEXT,
          status_code TEXT REFERENCES status(code),
          referred_by TEXT, last_result TEXT,
          created_at TEXT NOT NULL, updated_at TEXT NOT NULL, deleted_at TEXT, legacy_id TEXT);
        CREATE INDEX ix_contact_deleted ON contact(deleted_at);
        CREATE INDEX ix_contact_status ON contact(status_code);

        CREATE TABLE contact_person(
          id INTEGER PRIMARY KEY, contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          name TEXT NOT NULL, job_title TEXT, phone TEXT, email TEXT, note TEXT);
        CREATE INDEX ix_contact_person_contact ON contact_person(contact_id);

        CREATE TABLE address(
          id INTEGER PRIMARY KEY, contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          kind TEXT NOT NULL DEFAULT 'business', street TEXT, zip TEXT, city TEXT, country TEXT);
        CREATE INDEX ix_address_contact ON address(contact_id);

        CREATE TABLE phone(
          id INTEGER PRIMARY KEY, contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          kind TEXT NOT NULL DEFAULT 'business', number TEXT NOT NULL, normalized TEXT NOT NULL DEFAULT '');
        CREATE INDEX ix_phone_contact ON phone(contact_id);

        CREATE TABLE email(
          id INTEGER PRIMARY KEY, contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          kind TEXT NOT NULL DEFAULT 'business', address TEXT NOT NULL);
        CREATE INDEX ix_email_contact ON email(contact_id);

        CREATE TABLE tag(id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE);
        CREATE TABLE contact_tag(
          contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          tag_id INTEGER NOT NULL REFERENCES tag(id) ON DELETE CASCADE,
          PRIMARY KEY(contact_id, tag_id));
        CREATE INDEX ix_contact_tag_tag ON contact_tag(tag_id);

        CREATE TABLE activity(
          id INTEGER PRIMARY KEY,
          type TEXT NOT NULL DEFAULT 'task', subject TEXT NOT NULL DEFAULT '', details TEXT, location TEXT,
          start TEXT NOT NULL, "end" TEXT, all_day INTEGER NOT NULL DEFAULT 0,
          priority TEXT NOT NULL DEFAULT 'normal', done_at TEXT, result TEXT,
          created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE INDEX ix_activity_start ON activity(start);
        CREATE TABLE activity_contact(
          activity_id INTEGER NOT NULL REFERENCES activity(id) ON DELETE CASCADE,
          contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          PRIMARY KEY(activity_id, contact_id));
        CREATE INDEX ix_activity_contact_contact ON activity_contact(contact_id);

        CREATE TABLE history(
          id INTEGER PRIMARY KEY, contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          type TEXT NOT NULL, occurred_at TEXT NOT NULL, subject TEXT NOT NULL DEFAULT '', details TEXT,
          activity_id INTEGER REFERENCES activity(id) ON DELETE SET NULL, created_at TEXT NOT NULL);
        CREATE INDEX ix_history_contact ON history(contact_id, occurred_at);

        CREATE TABLE note(
          id INTEGER PRIMARY KEY, contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          text TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE INDEX ix_note_contact ON note(contact_id);

        CREATE TABLE attachment(
          id INTEGER PRIMARY KEY, owner_type TEXT NOT NULL, owner_id INTEGER NOT NULL,
          file_name TEXT NOT NULL, stored_name TEXT NOT NULL, size INTEGER NOT NULL, sha256 TEXT NOT NULL,
          created_at TEXT NOT NULL);
        CREATE INDEX ix_attachment_owner ON attachment(owner_type, owner_id);
        CREATE INDEX ix_attachment_stored ON attachment(stored_name);

        CREATE TABLE saved_search(id INTEGER PRIMARY KEY, name TEXT NOT NULL, filter_json TEXT NOT NULL);

        CREATE VIRTUAL TABLE contact_fts USING fts5(body, tokenize = 'unicode61 remove_diacritics 2');
        """,

        // 2: key/value table (demo flag); all-day rows are converted to the exclusive-end rule in ConvertAllDayRows
        """
        CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        """,

        // 3: data care: "ignore this kind of issue at this contact" (purging the contact removes the rows)
        """
        CREATE TABLE IF NOT EXISTS quality_ignore(
          contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          kind TEXT NOT NULL, created_at TEXT NOT NULL,
          PRIMARY KEY(contact_id, kind));
        """,

        // 4: ids are never reused (AUTOINCREMENT) for contacts, history, activities, notes and attachments: after a purge the next new row
        //    must not get the number of a deleted one (old exports, printouts, scripts and backups refer to numbers). SQLite cannot add
        //    AUTOINCREMENT to a table, so each table is rebuilt (create, copy with the same ids, drop, rename, indexes). Runs with foreign keys
        //    off (set before the transaction, see Migrate) and ends with a foreign key check.
        """
        CREATE TABLE contact_new(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          kind TEXT NOT NULL DEFAULT 'person',
          salutation TEXT, title TEXT, first_name TEXT, last_name TEXT, company TEXT,
          job_title TEXT, department TEXT,
          status_code TEXT REFERENCES status(code),
          referred_by TEXT, last_result TEXT,
          created_at TEXT NOT NULL, updated_at TEXT NOT NULL, deleted_at TEXT, legacy_id TEXT);
        INSERT INTO contact_new(id,kind,salutation,title,first_name,last_name,company,job_title,department,status_code,referred_by,last_result,created_at,updated_at,deleted_at,legacy_id)
          SELECT id,kind,salutation,title,first_name,last_name,company,job_title,department,status_code,referred_by,last_result,created_at,updated_at,deleted_at,legacy_id FROM contact;
        DROP TABLE contact;
        ALTER TABLE contact_new RENAME TO contact;
        CREATE INDEX ix_contact_deleted ON contact(deleted_at);
        CREATE INDEX ix_contact_status ON contact(status_code);

        CREATE TABLE activity_new(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          type TEXT NOT NULL DEFAULT 'task', subject TEXT NOT NULL DEFAULT '', details TEXT, location TEXT,
          start TEXT NOT NULL, "end" TEXT, all_day INTEGER NOT NULL DEFAULT 0,
          priority TEXT NOT NULL DEFAULT 'normal', done_at TEXT, result TEXT,
          created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        INSERT INTO activity_new(id,type,subject,details,location,start,"end",all_day,priority,done_at,result,created_at,updated_at)
          SELECT id,type,subject,details,location,start,"end",all_day,priority,done_at,result,created_at,updated_at FROM activity;
        DROP TABLE activity;
        ALTER TABLE activity_new RENAME TO activity;
        CREATE INDEX ix_activity_start ON activity(start);

        CREATE TABLE history_new(
          id INTEGER PRIMARY KEY AUTOINCREMENT, contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          type TEXT NOT NULL, occurred_at TEXT NOT NULL, subject TEXT NOT NULL DEFAULT '', details TEXT,
          activity_id INTEGER REFERENCES activity(id) ON DELETE SET NULL, created_at TEXT NOT NULL);
        INSERT INTO history_new(id,contact_id,type,occurred_at,subject,details,activity_id,created_at)
          SELECT id,contact_id,type,occurred_at,subject,details,activity_id,created_at FROM history;
        DROP TABLE history;
        ALTER TABLE history_new RENAME TO history;
        CREATE INDEX ix_history_contact ON history(contact_id, occurred_at);

        CREATE TABLE note_new(
          id INTEGER PRIMARY KEY AUTOINCREMENT, contact_id INTEGER NOT NULL REFERENCES contact(id) ON DELETE CASCADE,
          text TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        INSERT INTO note_new(id,contact_id,text,created_at,updated_at) SELECT id,contact_id,text,created_at,updated_at FROM note;
        DROP TABLE note;
        ALTER TABLE note_new RENAME TO note;
        CREATE INDEX ix_note_contact ON note(contact_id);

        CREATE TABLE attachment_new(
          id INTEGER PRIMARY KEY AUTOINCREMENT, owner_type TEXT NOT NULL, owner_id INTEGER NOT NULL,
          file_name TEXT NOT NULL, stored_name TEXT NOT NULL, size INTEGER NOT NULL, sha256 TEXT NOT NULL,
          created_at TEXT NOT NULL);
        INSERT INTO attachment_new(id,owner_type,owner_id,file_name,stored_name,size,sha256,created_at)
          SELECT id,owner_type,owner_id,file_name,stored_name,size,sha256,created_at FROM attachment;
        DROP TABLE attachment;
        ALTER TABLE attachment_new RENAME TO attachment;
        CREATE INDEX ix_attachment_owner ON attachment(owner_type, owner_id);
        CREATE INDEX ix_attachment_stored ON attachment(stored_name);
        """,

        // 5: data care: "these contacts are no duplicates of each other" (the key is the sorted list of contact ids, e.g. "3,17,42")
        """
        CREATE TABLE IF NOT EXISTS duplicate_ignore(
          ids TEXT PRIMARY KEY, created_at TEXT NOT NULL);
        """,

        // 6: built-in statuses carry a key ("customer", "prospect", ...) so the UI can show their label in the language of the user until
        //    the user renames them. Only rows that still have the code and the English label of the seed get a key; nothing else is touched.
        //    The statements run in a code step (AddBuiltinKeys) so that the migration can be repeated safely (ALTER TABLE has no IF NOT EXISTS).
        "SELECT 1;",

        // 7: language-neutral stored values. Types, priorities and kinds used to be stored as German words; they are stable keys now
        //    ("call", "meeting", "high", "business", ...). The statements come from LegacyValues (the old German words live only there).
        LegacyValues.MigrationSql,

        // 8: "does this contact exist already?" without scanning all contacts: normalised company and name keys per contact (filled by a
        //    code step for the existing rows, kept up to date with the search index) and indexes on the columns the lookups use.
        """
        CREATE TABLE IF NOT EXISTS contact_key(
          contact_id INTEGER PRIMARY KEY REFERENCES contact(id) ON DELETE CASCADE,
          company_key TEXT NOT NULL DEFAULT '', name_key TEXT NOT NULL DEFAULT '');
        CREATE INDEX IF NOT EXISTS ix_contact_key_company ON contact_key(company_key) WHERE company_key <> '';
        CREATE INDEX IF NOT EXISTS ix_contact_key_name ON contact_key(name_key) WHERE name_key <> '';
        CREATE INDEX IF NOT EXISTS ix_phone_normalized ON phone(normalized);
        CREATE INDEX IF NOT EXISTS ix_email_address ON email(address COLLATE NOCASE);
        CREATE INDEX IF NOT EXISTS ix_address_zip ON address(zip);
        """,

        // 9: labels (kinds) of phone numbers, email addresses and addresses become data: the built-in ones plus labels the user makes, with an
        //    order, a hidden flag and one default per category. Phones, emails and addresses keep storing the key ("business", "mobile", "custom-7").
        //    The seed carries the English words of the string table (a test checks that); a built-in label shows in the language of the user
        //    until it is renamed (builtin_key), like the statuses.
        """
        CREATE TABLE IF NOT EXISTS labels(
          id INTEGER PRIMARY KEY AUTOINCREMENT, category TEXT NOT NULL, key TEXT NOT NULL, label TEXT NOT NULL, builtin_key TEXT,
          sort INTEGER NOT NULL DEFAULT 0, hidden INTEGER NOT NULL DEFAULT 0, is_default INTEGER NOT NULL DEFAULT 0,
          UNIQUE(category, key));
        INSERT OR IGNORE INTO labels(category,key,label,builtin_key,sort,hidden,is_default) VALUES
          ('phone','business','Business','business',1,0,1),
          ('phone','mobile','Mobile','mobile',2,0,0),
          ('phone','fax','Fax','fax',3,0,0),
          ('phone','private','Private','private',4,0,0),
          ('phone','central','Main line','central',5,0,0),
          ('email','business','Business','business',1,0,1),
          ('email','private','Private','private',2,0,0),
          ('address','business','Business','business',1,0,1),
          ('address','private','Private','private',2,0,0),
          ('address','invoice','Invoice','invoice',3,0,0),
          ('address','delivery','Delivery','delivery',4,0,0);
        """,
    };


    /// <summary>C# steps that run inside the transaction of a migration, after its SQL (key = target schema version).</summary>
    private static readonly Dictionary<int, Action<SqliteConnection, SqliteTransaction>> CodeSteps = new()
    {
        [2] = ConvertAllDayRows,
        [6] = AddBuiltinKeys,
        [8] = BackfillContactKeys,
    };

    private static void AddBuiltinKeys(SqliteConnection conn, SqliteTransaction tx)
    {
        void Run(string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        bool hasColumn;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('status') WHERE name='builtin_key'";
            hasColumn = Convert.ToInt64(cmd.ExecuteScalar()) > 0;
        }
        if (!hasColumn) Run("ALTER TABLE status ADD COLUMN builtin_key TEXT");
        // only rows that still have the code and the English label of the seed get a key; nothing else is touched
        Run("UPDATE status SET builtin_key='customer' WHERE code='CUS' AND label='Customer'");
        Run("UPDATE status SET builtin_key='prospect' WHERE code='PRO' AND label='Prospect'");
        Run("UPDATE status SET builtin_key='supplier' WHERE code='SUP' AND label='Supplier'");
        Run("UPDATE status SET builtin_key='partner' WHERE code='PAR' AND label='Partner'");
        Run("UPDATE status SET builtin_key='other' WHERE code='OTH' AND label='Other'");
    }

    private static void BackfillContactKeys(SqliteConnection conn, SqliteTransaction tx)
    {
        var rows = new List<(long Id, string? First, string? Last, string? Company)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id, first_name, last_name, company FROM contact";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                rows.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
        }
        foreach (var (id, first, last, company) in rows)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO contact_key(contact_id,company_key,name_key) VALUES(@i,@c,@n)";
            cmd.Parameters.AddWithValue("@i", id);
            cmd.Parameters.AddWithValue("@c", ContactKeys.Company(company));
            cmd.Parameters.AddWithValue("@n", ContactKeys.Name(first, last));
            cmd.ExecuteNonQuery();
        }
    }

    private static int ForeignKeyViolations(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM pragma_foreign_key_check";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>
    /// All-day rows used to end at 23:59 of the last day. The rule is now: start 00:00 of the first day, end 00:00 of the day
    /// after the last day (exclusive). Rows that already have the canonical shape are left alone.
    /// </summary>
    private static void ConvertAllDayRows(SqliteConnection conn, SqliteTransaction tx)
    {
        var rows = new List<(long Id, string Start, string? End)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id, start, \"end\" FROM activity WHERE all_day = 1";
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows.Add((r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }

        foreach (var (id, startText, endText) in rows)
        {
            var start = Iso.Parse(startText);
            var end = endText == null ? (DateTimeOffset?)null : Iso.Parse(endText);
            var (newStart, newEnd) = AllDay.Canonical(start, end);
            var s = Iso.Format(newStart);
            var e = Iso.Format(newEnd);
            if (s == startText && e == endText) continue;
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE activity SET start=@s, \"end\"=@e WHERE id=@id";
            cmd.Parameters.AddWithValue("@s", s);
            cmd.Parameters.AddWithValue("@e", e);
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Creates the folder, the database and the attachments folder if needed, and migrates the schema.</summary>
    public static RegardDatabase Open(string dataDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);
        var db = new RegardDatabase(dataDir);
        Directory.CreateDirectory(db.DataDir);
        Directory.CreateDirectory(db.AttachmentsDir);
        db.Migrate();
        return db;
    }

    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = false, // no pooled handles: temp folders, backup and restore must be able to delete the files
    }.ToString();

    /// <summary>Opens a new connection with foreign keys on and the <c>fold</c> SQL function registered.</summary>
    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        var conn = new SqliteConnection(ConnectionString);
        try
        {
            await conn.OpenAsync(ct);
            Prepare(conn);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    private static void Prepare(SqliteConnection conn)
    {
        conn.CreateFunction<string?, string>("fold", s => TextFold.Fold(s), isDeterministic: true);
        conn.CreateFunction<string?, string>("foldx", s => TextFold.FoldExpanded(s), isDeterministic: true);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = NORMAL;";
        cmd.ExecuteNonQuery();
    }

    private void Migrate()
    {
        using var conn = new SqliteConnection(ConnectionString);
        conn.Open();
        Prepare(conn);

        long version;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version";
            version = (long)cmd.ExecuteScalar()!;
        }
        if (version > Migrations.Length)
            throw new InvalidOperationException(
                $"The database has schema version {version}, but this Regard version only knows {Migrations.Length}. Please update Regard.");

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA journal_mode = WAL";
            cmd.ExecuteNonQuery();
        }

        // Rebuilding tables (migration 4) needs foreign keys off, and that cannot be changed inside a transaction.
        if (version < 4)
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA foreign_keys = OFF";
                cmd.ExecuteNonQuery();
            }

        for (var v = (int)version; v < Migrations.Length; v++)
        {
            using var tx = conn.BeginTransaction();
            var rebuild = v + 1 == 4;   // the table rebuilds must not break a single reference; rows that were already dangling stay as they are
            var violationsBefore = rebuild ? ForeignKeyViolations(conn, tx) : 0;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = Migrations[v];
                cmd.ExecuteNonQuery();
            }
            if (rebuild && ForeignKeyViolations(conn, tx) > violationsBefore)
                throw new InvalidOperationException(Loc.Get("Database.Error.MigrationRolledBack"));
            if (CodeSteps.TryGetValue(v + 1, out var step)) step(conn, tx);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"PRAGMA user_version = {v + 1}";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
}
