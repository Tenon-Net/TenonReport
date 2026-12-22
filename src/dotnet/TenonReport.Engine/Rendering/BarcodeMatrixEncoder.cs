using System.Text;
using TenonReport.Contracts;
using ZXing;
using ZXing.OneD;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace TenonReport.Engine.Rendering;

internal static class BarcodeMatrixEncoder
{
    public const int MaxCode128Characters = 80;
    public const int MaxQrUtf8Bytes = 1200;

    public static bool TryEncode(
        BarcodeSymbology symbology,
        string payload,
        QrErrorCorrectionLevel qrEccLevel,
        out bool[]? bars1D,
        out bool[,]? matrix2D,
        out DiagnosticCode errorCode,
        out string? errorMessage,
        out string? suggestion)
    {
        bars1D = null;
        matrix2D = null;
        errorCode = DiagnosticCode.INVALID_SCHEMA;
        errorMessage = null;
        suggestion = null;

        return symbology switch
        {
            BarcodeSymbology.Code128 => TryEncodeCode128(payload, out bars1D, out errorCode, out errorMessage, out suggestion),
            BarcodeSymbology.QrCode => TryEncodeQrCode(payload, qrEccLevel, out matrix2D, out errorCode, out errorMessage),
            _ => Fail($"不支持的条码制式 '{symbology}'。", DiagnosticCode.INVALID_SCHEMA, null, out errorCode, out errorMessage, out suggestion)
        };
    }

    private static bool TryEncodeCode128(
        string payload,
        out bool[]? bars,
        out DiagnosticCode errorCode,
        out string? errorMessage,
        out string? suggestion)
    {
        bars = null;

        if (payload.Length > MaxCode128Characters)
        {
            return Fail(
                $"Code128 一维条码内容长度（{payload.Length} 字符）超过上限（最多 {MaxCode128Characters} 个字符）。",
                DiagnosticCode.FIELD_TYPE_MISMATCH,
                "qrCode",
                out errorCode,
                out errorMessage,
                out suggestion);
        }

        foreach (var ch in payload)
        {
            if (ch > 0x7F)
            {
                return Fail(
                    $"Code128 一维条码仅支持标准 ASCII 可打印字符，检测到非 ASCII 字符 '{ch}'；如需编码中文或多语种文本，请改用二维码（qrCode）。",
                    DiagnosticCode.FIELD_TYPE_MISMATCH,
                    "qrCode",
                    out errorCode,
                    out errorMessage,
                    out suggestion);
            }

            if (ch < 0x20 || ch == 0x7F)
            {
                return Fail(
                    $"Code128 一维条码不支持换行或控制字符（0x{(int)ch:X2}）。",
                    DiagnosticCode.FIELD_TYPE_MISMATCH,
                    null,
                    out errorCode,
                    out errorMessage,
                    out suggestion);
            }
        }

        try
        {
            var writer = new Code128Writer();
            var encoded = writer.encode(payload);
            if (encoded is null || encoded.Length == 0)
            {
                return Fail("Code128 条码编码结果为空。", DiagnosticCode.INVALID_SCHEMA, null, out errorCode, out errorMessage, out suggestion);
            }

            bars = encoded;
            errorCode = default;
            errorMessage = null;
            suggestion = null;
            return true;
        }
        catch (Exception ex)
        {
            return Fail($"Code128 条码编码失败：{ex.Message}", DiagnosticCode.FIELD_TYPE_MISMATCH, null, out errorCode, out errorMessage, out suggestion);
        }
    }

    private static bool TryEncodeQrCode(
        string payload,
        QrErrorCorrectionLevel eccLevel,
        out bool[,]? matrix,
        out DiagnosticCode errorCode,
        out string? errorMessage)
    {
        matrix = null;
        string? unusedSuggestion;

        var utf8ByteCount = Encoding.UTF8.GetByteCount(payload);
        if (utf8ByteCount > MaxQrUtf8Bytes)
        {
            return Fail(
                $"QR 二维码内容长度（{utf8ByteCount} UTF-8 字节）超过受控上限（最多 {MaxQrUtf8Bytes} 字节）。",
                DiagnosticCode.FIELD_TYPE_MISMATCH,
                null,
                out errorCode,
                out errorMessage,
                out unusedSuggestion);
        }

        try
        {
            var hints = new Dictionary<EncodeHintType, object>
            {
                [EncodeHintType.CHARACTER_SET] = "UTF-8",
                [EncodeHintType.ERROR_CORRECTION] = MapEcc(eccLevel),
                [EncodeHintType.MARGIN] = 0
            };

            var writer = new QRCodeWriter();
            var bitMatrix = writer.encode(payload, BarcodeFormat.QR_CODE, 0, 0, hints);
            if (bitMatrix is null || bitMatrix.Width <= 0 || bitMatrix.Height <= 0)
            {
                return Fail("QR 二维码编码结果为空。", DiagnosticCode.INVALID_SCHEMA, null, out errorCode, out errorMessage, out unusedSuggestion);
            }

            // ZXing BitMatrix 索引顺序为 [x, y]（列优先），转置为 [row, col] 以便后续按行扫描与绘制。
            var result = new bool[bitMatrix.Height, bitMatrix.Width];
            for (var r = 0; r < bitMatrix.Height; r++)
            {
                for (var c = 0; c < bitMatrix.Width; c++)
                {
                    result[r, c] = bitMatrix[c, r];
                }
            }

            matrix = result;
            errorCode = default;
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            return Fail($"QR 二维码编码失败：{ex.Message}", DiagnosticCode.FIELD_TYPE_MISMATCH, null, out errorCode, out errorMessage, out unusedSuggestion);
        }
    }

    private static ErrorCorrectionLevel MapEcc(QrErrorCorrectionLevel level) => level switch
    {
        QrErrorCorrectionLevel.L => ErrorCorrectionLevel.L,
        QrErrorCorrectionLevel.Q => ErrorCorrectionLevel.Q,
        QrErrorCorrectionLevel.H => ErrorCorrectionLevel.H,
        _ => ErrorCorrectionLevel.M
    };

    private static bool Fail(
        string message,
        DiagnosticCode code,
        string? suggest,
        out DiagnosticCode errorCode,
        out string? errorMessage,
        out string? suggestion)
    {
        errorCode = code;
        errorMessage = message;
        suggestion = suggest;
        return false;
    }
}
