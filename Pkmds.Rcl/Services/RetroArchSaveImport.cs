using System.Buffers.Binary;

namespace Pkmds.Rcl.Services;

internal static class RetroArchSaveImport
{
    internal static bool IsCompressed(ReadOnlySpan<byte> data)
    {
        // RZIP v1 uses DEFLATE and v2 uses Zstandard. The header also declares the
        // uncompressed chunk size (4 bytes) and total size (8 bytes).
        return data.Length >= 20 &&
               (data.StartsWith("#RZIPv\u0001#"u8) || data.StartsWith("#RZIPv\u0002#"u8)) &&
               BinaryPrimitives.ReadUInt32LittleEndian(data[8..]) != 0 &&
               BinaryPrimitives.ReadUInt64LittleEndian(data[12..]) != 0;
    }

    internal static async Task<bool> ShowWarningIfCompressedAsync(byte[] data, IDialogService dialogService)
    {
        if (!IsCompressed(data))
        {
            return false;
        }

        await dialogService.ShowMessageBoxAsync("Compressed RetroArch save",
            "This file uses RetroArch save compression. PKMDS needs an uncompressed copy. " +
            "Back up your original save. In RetroArch, open Settings → Saving and turn off " +
            "Save File: Compression (called SaveRAM Compression in some versions). " +
            "If the setting is hidden, turn on Show Advanced Settings under Settings → User Interface. " +
            "Save again in-game, close the game in RetroArch, and upload the newly written .srm file.");
        return true;
    }
}
