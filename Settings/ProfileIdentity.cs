namespace Donutz_VR_HUD.Settings
{
    internal sealed record ProfileIdentity(string Game, string Car)
    {
        public static ProfileIdentity? FromDetection(string? game, string? car)
        {
            return string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(car)
                ? null
                : new ProfileIdentity(game.Trim(), car.Trim());
        }

        public static bool GamesMatch(string? first, string? second)
        {
            if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
                return false;

            first = first.Trim();
            second = second.Trim();
            return first.Contains(second, StringComparison.OrdinalIgnoreCase) ||
                   second.Contains(first, StringComparison.OrdinalIgnoreCase);
        }

        public bool Matches(ProfileIdentity other) =>
            GamesMatch(Game, other.Game) && string.Equals(Car, other.Car, StringComparison.OrdinalIgnoreCase);

        public Profile? FindExactProfile(IEnumerable<Profile> profiles) => profiles
            .Where(p => GamesMatch(p.GameProcessName, Game) &&
                        string.Equals(p.CarModel?.Trim(), Car, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => string.Equals(p.GameProcessName?.Trim(), Game, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
    }
}
