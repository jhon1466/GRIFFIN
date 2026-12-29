namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Darkov hub settings and mobile custom HUD/keybind layouts.</summary>
    public static partial class DarkovHub
    {
        // ---- settings & mobile custom HUD/keybind layouts (26084/26085, 26086/26087, 26112/26113) ---------------------------------------------------

        private static (List<(ushort, byte[])>, bool) SaveSettings(PbMsg request, DarkovProfile profile)
        {
            uint platform = (uint)request.U(1);
            if (!profile.SettingGroups.TryGetValue(platform, out var values))
                profile.SettingGroups[platform] = values = [];
            foreach (PbMsg entry in request.Msgs(2))
            {
                uint settingId = (uint)entry.U(1);
                byte[] valueBytes = entry.Raw(2) ?? [];
                values[settingId] = Convert.ToBase64String(valueBytes);
            }
            return ([(SetSettingReply, new PbW().M(1, DarkovWire.Settings(profile)).ToArray())], true);
        }

        private static (List<(ushort, byte[])>, bool) SaveOptionLayouts(PbMsg request, DarkovProfile profile)
        {
            foreach (PbMsg entry in request.Msgs(1))
            {
                uint optionId = (uint)entry.U(1);
                byte[] layoutBytes = entry.Raw(2) ?? [];
                profile.OptionLayouts[optionId] = Convert.ToBase64String(layoutBytes);
            }
            var reply = new PbW();
            foreach ((uint optionId, string b64) in profile.OptionLayouts.OrderBy(p => p.Key))
                reply.M(1, new PbW().V(1, optionId).B(2, Convert.FromBase64String(b64 ?? "")));
            return ([(SetOptionLayoutsReply, reply.ToArray())], true);
        }
    }
}
