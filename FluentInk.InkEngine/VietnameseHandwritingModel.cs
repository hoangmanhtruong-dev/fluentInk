using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace FluentInk.InkEngine;

internal sealed class VietnameseHandwritingModel : IDisposable
{
    private readonly InferenceSession _encoder,
        _decoder;
    private readonly string[] _vocabulary;

    public VietnameseHandwritingModel(string folder)
    {
        var vocab = Path.Combine(folder, "vocab.txt");
        var encoder = Path.Combine(folder, "encoder_fp16.onnx");
        var decoder = Path.Combine(folder, "decoder_fp16.onnx");
        if (!File.Exists(vocab) || !File.Exists(encoder) || !File.Exists(decoder))
            throw new InvalidOperationException(
                "Chưa có mô hình tiếng Việt. Cài một lần bằng tools/Install-VietnameseHandwriting.ps1 rồi mở lại nhận dạng."
            );
        _vocabulary = File.ReadAllLines(vocab, Encoding.UTF8);
        if (
            _vocabulary.Length != 233
            || !_vocabulary.Take(4).SequenceEqual(["<pad>", "<sos>", "<eos>", "*"])
        )
            throw new InvalidDataException("Từ vựng mô hình tiếng Việt không đúng phiên bản.");

        using var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount),
            InterOpNumThreads = 1,
        };
        _encoder = new InferenceSession(encoder, options);
        try
        {
            _decoder = new InferenceSession(decoder, options);
        }
        catch
        {
            _encoder.Dispose();
            throw;
        }
    }

    public string Recognize(DenseTensor<float> image, CancellationToken cancellationToken)
    {
        using var encoded = _encoder.Run([NamedOnnxValue.CreateFromTensor("image", image)]);
        var memory = NamedOnnxValue.CreateFromTensor("memory", encoded.Single().AsTensor<float>());
        var tokens = new List<long> { 1 };
        var output = new StringBuilder();
        for (int i = 0; i < 128; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var input = new DenseTensor<long>(tokens.ToArray(), [tokens.Count, 1]);
            using var decoded = _decoder.Run([
                NamedOnnxValue.CreateFromTensor("tokens", input),
                memory,
            ]);
            var scores = decoded.Single().AsTensor<float>();
            int best = 2;
            for (int k = 4; k < _vocabulary.Length; k++)
                if (scores[0, k] > scores[0, best])
                    best = k;
            if (best == 2)
                break;
            tokens.Add(best);
            output.Append(_vocabulary[best]);
        }
        return output.ToString().Trim();
    }

    public void Dispose()
    {
        _decoder.Dispose();
        _encoder.Dispose();
    }
}
