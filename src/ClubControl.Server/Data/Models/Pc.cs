using System;
using ClubControl.Shared;

namespace ClubControl.Server.Data.Models;

/// <summary>
/// A billable thing: a networked gaming PC (auto-discovered once its client connects), an
/// offline PC with no LAN connection, or a non-computer resource like a billiard table or a PS5 room - the
/// latter two are created manually by the admin (<see cref="IsManual"/>) and never get a lock
/// screen, online tracking, or power commands, since there is no client running for them.
/// Unassigned/new PCs (Number/TariffId null) show as "New PC" in the admin panel.
/// </summary>
public class Pc
{
    public int Id { get; set; }
    public Guid MachineGuid { get; set; }

    public ResourceKind Kind { get; set; } = ResourceKind.Computer;
    public bool IsManual { get; set; }

    public int? Number { get; set; }

    /// <summary>Admin-chosen label for an Other resource ("Table 3", "PS5 room"); shown on its card and in reports. Empty for computers.</summary>
    public string Name { get; set; } = "";

    public int? TariffId { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>Players on this PC get the game screen instead of the Windows desktop (SPEC 7d). Only for networked computers.</summary>
    public bool GameScreen { get; set; }

    public string IpAddress { get; set; } = "";
    public string MacAddress { get; set; } = "";
    public string Hostname { get; set; } = "";

    public PcState State { get; set; } = PcState.Free;

    public bool IsOnline { get; set; }
    public DateTime LastHeartbeatUtc { get; set; }

    /// <summary>
    /// SHA-256 hash of this PC's auth token (see ClubHub.Heartbeat and PcTokenHasher), null until
    /// the admin has configured it (assigned a number/tariff) and it has heartbeated at least
    /// once since. Once set, every future heartbeat for this MachineGuid must present the
    /// matching token - this is what stops a second client from impersonating this PC merely by
    /// knowing or guessing its GUID.
    /// </summary>
    public string? AuthTokenHash { get; set; }

    public bool IsConfigured => Number.HasValue && TariffId.HasValue;

    /// <summary>A deleted PC that had history is kept under this name prefix ("*Old PC 6") so reports still show it.</summary>
    public const string RetiredPrefix = "*Old ";

    public bool IsRetired => Name.StartsWith(RetiredPrefix, StringComparison.Ordinal);
}
