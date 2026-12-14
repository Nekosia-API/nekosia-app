using System.Globalization;
using AnimeImages.Core;
using Microsoft.Data.Sqlite;

namespace AnimeImages.Data.Repositories;

internal static class ImageIdsRepository
{
	private static readonly Lock Lock = new();
	private static SqliteConnection? _database;

	internal static void Initialize()
	{
		lock (Lock)
		{
			if (_database != null) return;

			var database = new SqliteConnection(new SqliteConnectionStringBuilder
			{
				DataSource = Path.Combine(Program.AppData, "ids.db"),
				Pooling = false
			}.ToString());
			database.Open();
			_database = database;

			using SqliteCommand command = database.CreateCommand();
			command.CommandText = """
			                      PRAGMA journal_mode=WAL;
			                      PRAGMA synchronous=NORMAL;
			                      PRAGMA mmap_size=268435456;
			                      CREATE TABLE IF NOT EXISTS ImageIds (Id TEXT PRIMARY KEY, ImageUrl TEXT, BooruUrl TEXT, MainColor TEXT, ColorPalette TEXT, FetchDate DATETIME DEFAULT CURRENT_TIMESTAMP);
			                      CREATE INDEX IF NOT EXISTS idx_imageids_fetchdate ON ImageIds(FetchDate DESC);
			                      """;
			command.ExecuteNonQuery();
		}
	}

	internal static void Shutdown()
	{
		lock (Lock)
		{
			_database?.Dispose();
			_database = null;
		}
	}

	internal static void ClearCollection()
	{
		lock (Lock)
		{
			if (_database == null) throw new InvalidOperationException("The collection database is unavailable.");
			using SqliteCommand command = _database.CreateCommand();
			command.CommandText = "DELETE FROM ImageIds;";
			command.ExecuteNonQuery();
		}
	}

	internal static void SaveImageIdToDatabase(string imageId, string imageUrl, string booruUrl, string mainColor,
		string[] colorPalette)
	{
		lock (Lock)
		{
			if (_database == null) return;

			using SqliteCommand command = _database.CreateCommand();
			command.CommandText =
				"INSERT OR IGNORE INTO ImageIds (Id, ImageUrl, BooruUrl, MainColor, ColorPalette) VALUES (@Id, @ImageUrl, @BooruUrl, @MainColor, @ColorPalette)";
			command.Parameters.AddWithValue("@Id", imageId);
			command.Parameters.AddWithValue("@ImageUrl", imageUrl);
			command.Parameters.AddWithValue("@BooruUrl", booruUrl);
			command.Parameters.AddWithValue("@MainColor", mainColor);
			command.Parameters.AddWithValue("@ColorPalette", string.Join(",", colorPalette));
			command.ExecuteNonQuery();
		}
	}

	internal static string? GetImageUrlById(string imageId)
	{
		lock (Lock)
		{
			if (_database == null) return null;

			using SqliteCommand command = _database.CreateCommand();
			command.CommandText = "SELECT ImageUrl FROM ImageIds WHERE Id = @Id";
			command.Parameters.AddWithValue("@Id", imageId);
			return command.ExecuteScalar() as string;
		}
	}

	internal static int GetImageCount()
	{
		lock (Lock)
		{
			if (_database == null) return 0;

			using SqliteCommand command = _database.CreateCommand();
			command.CommandText = "SELECT COUNT(*) FROM ImageIds";
			return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
		}
	}

	internal static
		List<(string Id, string ImageUrl, string BooruUrl, string MainColor, string[] ColorPalette, DateTime FetchDate)>
		GetAllImageIds()
	{
		lock (Lock)
		{
			List<(string Id, string ImageUrl, string BooruUrl, string MainColor, string[] ColorPalette, DateTime
				FetchDate)> result = [];
			if (_database == null) return result;

			using SqliteCommand command = _database.CreateCommand();
			command.CommandText =
				"SELECT Id, ImageUrl, BooruUrl, MainColor, ColorPalette, FetchDate FROM ImageIds ORDER BY FetchDate DESC";
			using SqliteDataReader reader = command.ExecuteReader();

			while (reader.Read())
			{
				result.Add((
					reader.GetString(0),
					reader.GetString(1),
					reader.GetString(2),
					reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
					reader.IsDBNull(4) ? [] : reader.GetString(4).Split(',', StringSplitOptions.RemoveEmptyEntries),
					DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc)));
			}

			return result;
		}
	}
}
