/// キャラセレシーンに「どのパネルを開くか」を渡すための入れ物
public static class CharacterSelectRequest
{
    public enum Panel { None, Mother, Girl }

    static Panel pending = Panel.None;

    public static void Set(Panel panel) => pending = panel;

    // 読んだら空に戻す(次に普通に入ったときに影響しないように)
    public static bool TryConsume(out Panel panel)
    {
        panel = pending;
        pending = Panel.None;
        return panel != Panel.None;
    }
}