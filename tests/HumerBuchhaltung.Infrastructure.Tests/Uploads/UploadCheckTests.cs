using System.Text;
using HumerBuchhaltung.Application.Uploads;

namespace HumerBuchhaltung.Infrastructure.Tests.Uploads;

[TestClass]
public sealed class UploadCheckTests
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n%âãÏÓ\n1 0 obj");
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];
    private static readonly byte[] Heic = [0x00, 0x00, 0x00, 0x18, .. "ftypheic"u8, 0x00, 0x00, 0x00, 0x00];
    private static readonly byte[] Webp = [.. "RIFF"u8, 0x24, 0x00, 0x00, 0x00, .. "WEBPVP8 "u8];

    // What a Windows program starts with; stands for "something that is not a document".
    private static readonly byte[] Program = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00];

    [TestMethod]
    public void Content_IsRecognisedByItsFirstBytes()
    {
        Assert.AreEqual(UploadKind.Pdf, UploadCheck.Detect(Pdf));
        Assert.AreEqual(UploadKind.Jpeg, UploadCheck.Detect(Jpeg));
        Assert.AreEqual(UploadKind.Png, UploadCheck.Detect(Png));
        Assert.AreEqual(UploadKind.Heic, UploadCheck.Detect(Heic));
        Assert.AreEqual(UploadKind.Webp, UploadCheck.Detect(Webp));
        Assert.IsNull(UploadCheck.Detect(Program));
        Assert.IsNull(UploadCheck.Detect("<html><script>"u8));
    }

    [TestMethod]
    public void Document_WithMatchingName_IsAccepted()
    {
        var result = UploadCheck.Inspect("Rechnung 2026-11.PDF", 120_000, Pdf);

        Assert.IsTrue(result.IsAccepted);
        Assert.AreEqual(UploadKind.Pdf, result.Kind);
    }

    [TestMethod]
    public void Program_CalledPdf_IsRejected_WhateverTheNameSays()
    {
        var result = UploadCheck.Inspect("rechnung.pdf", 120_000, Program);

        Assert.IsFalse(result.IsAccepted);
        Assert.AreEqual(UploadProblem.UnknownContent, result.Problem);
    }

    [TestMethod]
    public void Photo_CalledPdf_IsRejected_BecauseNameAndContentDisagree()
    {
        var result = UploadCheck.Inspect("beleg.pdf", 120_000, Jpeg);

        Assert.AreEqual(UploadProblem.NameDoesNotMatchContent, result.Problem);
        Assert.AreEqual(UploadKind.Jpeg, result.Kind);
    }

    [TestMethod]
    public void File_WithoutExtension_IsJudgedByContentAlone()
    {
        Assert.IsTrue(UploadCheck.Inspect("scan", 5_000, Png).IsAccepted);
        Assert.IsTrue(UploadCheck.Inspect(null, 5_000, Jpeg).IsAccepted);
    }

    [TestMethod]
    public void EmptyAndOversizedFiles_AreRejected()
    {
        Assert.AreEqual(UploadProblem.Empty, UploadCheck.Inspect("leer.pdf", 0, []).Problem);
        Assert.AreEqual(UploadProblem.TooLarge, UploadCheck.Inspect("riesig.pdf", UploadCheck.MaxBytes + 1, Pdf).Problem);
        Assert.IsTrue(UploadCheck.Inspect("gerade noch.pdf", UploadCheck.MaxBytes, Pdf).IsAccepted);
    }
}
