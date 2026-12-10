using RATracker.Models;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// A game and a player to hand the hub (host.Hub.PublishGame / PublishUser) when a test drives the pages
/// directly rather than through the fake RetroAchievements: a core set and a bonus set, some unlocked.
/// Images point at media.retroachievements.org; tests that load them route those requests to a local file.
/// </summary>
public static class SampleData
{
    public const string Media = "https://media.retroachievements.org";

    public static UserGameProgress Game()
    {
        DateTime earned = new DateTime(2026, 12, 1, 18, 30, 0, DateTimeKind.Utc);
        UserGameProgress game = new()
        {
            UserId = "SamplePlayer",
            GameId = 4242,
            GameTitle = "Sample Quest",
            ConsoleName = "SNES/Super Famicom",
            ConsoleId = 3,
            BadgeUri = Media + "/Images/004242.png",
            ImageBoxArt = Media + "/Images/004243.png",
            ImageTitle = Media + "/Images/004244.png",
            ImageIngame = Media + "/Images/004245.png",
            Publisher = "Sample Publisher",
            Developer = "Sample Developer",
            Genre = "Platformer",
            Released = "1991-11-21",
        };
        game.Achievements.AddRange(new[]
        {
            Core(101, "First Steps", "Finish the first level", 5, earned),
            Core(102, "Coin Collector", "Collect 100 coins", 10, earned.AddMinutes(20)),
            Core(103, "Secret Exit", "Find the first secret exit", 10, earned.AddMinutes(45)),
            Core(104, "Castle Crasher", "Beat the first castle", 25, null),
            Core(105, "Star Road", "Reach the Star Road", 25, null),
            Core(106, "The End", "Finish the game", 50, null),
            Bonus(201, "Speedy", "Finish the first level in 60 seconds", 10, earned.AddMinutes(5)),
            Bonus(202, "No Damage", "Beat a castle without getting hit", 25, null),
        });
        game.AchievementSets.AddRange(new[]
        {
            Set(1, "Sample Quest", AchievementSetType.Core, game.Achievements),
            Set(2, "Bonus", AchievementSetType.Bonus, game.Achievements),
        });
        game.TotalPoints = game.Achievements.Sum(a => a.Points);
        game.EarnedPoints = game.Achievements.Where(a => a.DateEarned != null).Sum(a => a.Points);
        return game;
    }

    public static UserSummary User() => new()
    {
        UserName = "SamplePlayer",
        LastGameID = 4242,
        TotalPoints = 12345,
        TotalTruePoints = 23456,
        Rank = 678,
        Motto = "Just one more try",
        UserPic = Media + "/UserPic/SamplePlayer.png",
    };

    private static Achievement Core(int id, string title, string description, int points, DateTime? earned) =>
        new()
        {
            Id = id, GameId = 4242, GameTitle = "Sample Quest", Title = title, Description = description, Points = points,
            TrueRatio = points * 2, BadgeUri = $"{Media}/Badge/{id}.png", DisplayOrder = id, DateEarned = earned,
            SetType = AchievementSetType.Core, SetId = 1, SetName = "Sample Quest",
        };

    private static Achievement Bonus(int id, string title, string description, int points, DateTime? earned)
    {
        Achievement a = Core(id, title, description, points, earned);
        a.SetType = AchievementSetType.Bonus;
        a.SetId = 2;
        a.SetName = "Bonus";
        return a;
    }

    private static AchievementSetProgress Set(long id, string name, AchievementSetType type, List<Achievement> all)
    {
        List<Achievement> mine = all.Where(a => a.SetId == id).ToList();
        return new AchievementSetProgress
        {
            SetId = id, SetName = name, SetType = type,
            TotalAchievements = mine.Count, EarnedAchievements = mine.Count(a => a.DateEarned != null),
            TotalPoints = mine.Sum(a => a.Points), EarnedPoints = mine.Where(a => a.DateEarned != null).Sum(a => a.Points),
        };
    }
}
