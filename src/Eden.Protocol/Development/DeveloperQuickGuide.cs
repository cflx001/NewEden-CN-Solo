using System.Net;
using Eden.Gameplay.Docking;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;

namespace Eden.Protocol.Development;

internal sealed record DeveloperQuickGuide(string Message) : PilotNotification("OnRemoteMessage")
{
    private const int JitaNavyAssemblyPlant = 60003760;

    // Build 3662168 displays CustomInfo through gameui.OnRemoteMessage for this session only.
    public override object?[] Arguments => ["CustomInfo", new Dictionary<string, object?> { ["info"] = new BlueUnicode(Message) }];

    internal static DeveloperQuickGuide For(PilotCallContext context)
    {
        var pilot = context.Pilot;
        bool docked = pilot.Position is null;
        bool capsule = pilot.ShipGroupId == FleetDefinitions.CapsuleGroup;
        string location = docked ? $"停靠 {pilot.DockedLocationId}" : "太空";
        string ship = WebUtility.HtmlEncode(pilot.ShipName.ReplaceLineEndings(" "));
        List<string> lines = [$"Eden GM 指令速查　星系 {pilot.SystemId} · {location}", $"当前舰船　{ship} · {pilot.ShipId}"];
        if (context.ControlledStructureId.HasValue)
        {
            lines.Add("当前正在控制建筑。请先释放控制，再使用舰船指令。");
            return new(string.Join("<br>", lines));
        }

        // Derive each hint from the same role map as command execution. Never dispatch a command here.
        bool Allowed(string verb) => (context.Roles & (long)DeveloperCommands.Roles[verb]) != 0;

        if (Allowed("/autofire"))
        {
            lines.Add("/autofire on 开启自动集火　off 关闭　next 换靶　status 查看");
        }
        if (Allowed("/heal"))
        {
            if (DeveloperRepairMenu.Available(context))
            {
                lines.Add("舰船维修与补电菜单　/gm menu");
            }
            lines.Add("修复舰船和装备并充电　/heal me");
            lines.Add("仅补充电容　/heal me capac=1");
        }
        if (docked)
        {
            if (!capsule && Allowed("/fit"))
            {
                lines.Add("装配　/fit me 装备类型ID");
            }
            if (!capsule && Allowed("/online"))
            {
                lines.Add("上线装备　/online me");
            }
            if (!capsule && Allowed("/copyship"))
            {
                lines.Add($"复制当前舰船　/copyship {pilot.ShipId} 1");
            }
            if (Allowed("/createitem"))
            {
                lines.Add("机库发放　/createitem 类型ID 数量");
                lines.Add("物品菜单　Insider → Type Browser");
            }
        }
        else if (Allowed("/getpos"))
        {
            lines.Add("查看当前坐标　/getpos");
        }
        if (!capsule && Allowed("/load"))
        {
            lines.Add("货舱发放　/load me 类型ID 数量");
        }
        if (Allowed("/giveskill"))
        {
            lines.Add("提升技能　/giveskill me 技能ID 等级");
        }
        if (Allowed("/tr"))
        {
            lines.Add($"传送到吉他 4-4　/tr me {JitaNavyAssemblyPlant}");
            lines.Add("目标右键　GM / WM Extras → TR me here!");
        }
        return new(string.Join("<br>", lines));
    }
}
