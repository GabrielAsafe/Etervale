using PristonTale.Persistence.Sqlite;

internal static class LocalTransferCommand
{
    public static int Run(List<string> args, string database, string? connection, string? explicitSqlite)
    {
        try
        {
            if (connection is not null || explicitSqlite is null)
                throw new ArgumentException("Offline transfer requires an explicit --sqlite <path>; PostgreSQL is not supported.");
            if (args.Count != 4)
                throw new ArgumentException("Usage: transfer-export|transfer-import <user> <backup.json> <save-journal-directory> --sqlite <path>");
            LocalAccountTransfer.RequireNoPendingSaves(args[3]);
            var password = Console.In.ReadLine() ?? throw new ArgumentException("Password required on stdin.");
            if (args[0].Equals("transfer-export", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = LocalAccountTransfer.Export(database, args[1], password);
                using var output = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.None);
                output.Write(bytes);
                output.Flush(flushToDisk: true);
                Console.WriteLine("Account exported (no password or hash in backup).");
            }
            else
            {
                using var input = File.OpenRead(args[2]);
                var bytes = LocalAccountTransfer.ReadFile(input);
                int count = LocalAccountTransfer.Import(database, bytes, args[1], password);
                Console.WriteLine($"Imported {count} character(s) into a new account.");
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
    }
}
