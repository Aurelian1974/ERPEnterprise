using System.Buffers.Binary;
using System.IO.Compression;

namespace Erp.Testing.Sql;

/// <summary>Arhive ZIP de test pentru limita de dupa dezarhivare (SEC-05).</summary>
public static class TestArchives
{
    /// <summary>O arhiva cu un singur fisier, care declara alta marime dezarhivata decat cea reala: un ZIP „urias” se face asa fara a scrie sutele de MB.</summary>
    public static byte[] Declaring(string entryName, byte[] content, uint declaredBytes, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = zip.CreateEntry(entryName, level).Open();
            entry.Write(content);
        }

        return Redeclared(buffer.ToArray(), declaredBytes);
    }

    /// <summary>Aceeasi arhiva, in care un fisier (implicit ultimul) declara alta marime dezarhivata.</summary>
    public static byte[] Redeclared(byte[] archive, uint declaredBytes, string? entryName = null)
    {
        var bytes = archive.ToArray();
        // Directorul central: semnatura PK\x01\x02, cu marimea dezarhivata la octetul 24.
        // Numele fisierului incepe la octetul 46.
        var directory = entryName is null
            ? bytes.AsSpan().LastIndexOf("PK\u0001\u0002"u8)
            : bytes.AsSpan().LastIndexOf(System.Text.Encoding.UTF8.GetBytes(entryName)) - 46;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(directory + 24), declaredBytes);
        return bytes;
    }
}
