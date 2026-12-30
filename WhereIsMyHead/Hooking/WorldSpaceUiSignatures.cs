namespace WhereIsMyHead.Hooking;

internal static class WorldSpaceUiSignatures
{
    public const string UpdatePattern =
        "40 53 56 57 48 83 EC 30 33 F6 48 89 6C 24 50 4C 89 74 24 60 48 8B F9 4C 89 7C 24 68 89 B1 ?? ?? ?? ??";

    public const int UpdatePatternLength = 34;
    public const int FunctionMinSize = 0x300;
    public const int FunctionMaxSize = 0x500;
    // Verified against ffxiv_dx11.exe RVA 0x77C3C0: body ends with C3 CC CC CC at +0x3D7 (size 0x3D8);
    // the adjacent reset helper begins at +0x3E0, so 0x3D8 keeps validation strictly inside the target body.
    public const int ValidationWindowBytes = 0x3D8;
    public const int LocatorThreshold = 8;

    // Confirmed UI3DModule offsets verified in ffxiv_dx11.exe at RVA 0x77C3C0.
    public const uint SortedObjectInfoCountOffset = 0x00014CD8u;
    public const uint NamePlateObjectInfoCountOffset = 0x00014E70u;
    public const uint CharacterObjectInfoCountOffset = 0x00015348u;
    public const uint MapObjectInfoCountOffset = 0x00015570u;
    public const uint TargetObjectInfoOffset = 0x00015578u;
    public const uint MemberInfoCountOffset = 0x00015E80u;
    public const uint FieldMarkerCountOffset = 0x00017428u;
    public const uint FieldMarkerCursorOffset = 0x0001742Cu;
    public const uint FieldMarkerBaseOffset = 0x00017444u;
}
