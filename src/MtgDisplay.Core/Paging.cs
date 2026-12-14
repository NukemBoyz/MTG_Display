namespace MtgDisplay.Core;

/// <summary>
/// Which matches are on which scoreboard page: hidden matches drop out and the rest close ranks, five to a page
/// (three in Commander and Two-Headed Giant, where a table shows up to four players, and two in Kings with its six).
/// </summary>
public static class Paging
{
    public const int PageSize = 5;
    public const int CommanderPageSize = 3;

    public const int KingsPageSize = 2;

    public static int SizeFor(GameState state) => state.LifeMode switch
    {
        GameState.Commander or GameState.Giant => CommanderPageSize,
        GameState.Kings => KingsPageSize,
        _ => PageSize,
    };

    public static List<int> Visible(GameState state)
    {
        var list = new List<int>(GameState.MatchCount);
        for (int i = 0; i < GameState.MatchCount; i++) if (!state.Matches[i].Hidden) list.Add(i);
        return list;
    }

    public static int PageCount(GameState state) => Math.Max(1, (Visible(state).Count + SizeFor(state) - 1) / SizeFor(state));

    /// <summary>The page number kept inside what exists (pages disappear as matches are hidden).</summary>
    public static int ClampPage(GameState state, int page) => Math.Clamp(page, 0, PageCount(state) - 1);

    public static List<int> PageIndexes(GameState state, int page) =>
        Visible(state).Skip(ClampPage(state, page) * SizeFor(state)).Take(SizeFor(state)).ToList();

    /// <summary>The page a match is shown on, or -1 while it is hidden.</summary>
    public static int PageOf(GameState state, int match)
    {
        int at = Visible(state).IndexOf(match);
        return at < 0 ? -1 : at / SizeFor(state);
    }
}
