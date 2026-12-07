namespace Griffin.GameServer.Services
{
    /// <summary>The commander level the server reasons with (level rewards...): every account is level 60, as SC_Login says.</summary>
    public interface ICommanderLevelService : IGameService
    {
        uint Level(uint uid);
    }

    public sealed class CommanderLevelService : ICommanderLevelService
    {
        public const uint MaxLevel = 60;

        public uint Level(uint uid) => MaxLevel;
    }
}
