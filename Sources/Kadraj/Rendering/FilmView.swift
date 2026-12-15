import CoreImage
import CoreMedia
import CoreVideo

/// How the picture of a video from elsewhere is meant to be shown. Phones write it lying on its side, other devices write
/// it squeezed, and a compositor gets it as it is in the file.
struct FilmView {
    /// Upright and with square pixels; zero: unknown
    private let size: CGSize
    /// Quarter turns and mirrors, nothing else occurs in films. Here y grows upwards, as it does for Core Image.
    private let turn: CGAffineTransform
    private var isLying: Bool { turn.a == 0 }
    /// nil: an ordinary picture
    let light: FilmLight?

    /// - transform: of the track, where y grows downwards
    init(size: CGSize, transform: CGAffineTransform, light: FilmLight?) {
        func sign(_ value: CGFloat) -> CGFloat { value < 0 ? -1 : 1 }
        self.size = size
        self.light = light
        turn = abs(transform.b) > abs(transform.a)
            ? CGAffineTransform(a: 0, b: -sign(transform.b), c: -sign(transform.c), d: 0, tx: 0, ty: 0)
            : CGAffineTransform(a: sign(transform.a), b: 0, c: 0, d: sign(transform.d), tx: 0, ty: 0)
    }

    func picture(in buffer: CVPixelBuffer) -> CIImage {
        // Not told sRGB here, for the same reason as in KadrajCompositor: the labels say so.
        let whole = light?.ordinary(buffer) ?? CIImage(cvPixelBuffer: buffer)
        // There may be more in it than is meant to be seen, for example 8 more lines below the 1080 of a camera.
        let clean = CVImageBufferGetCleanRect(buffer).intersection(whole.extent)
        let part = clean.isNull || clean.width < 1 || clean.height < 1 ? whole.extent : clean
        var lying = isLying ? CGSize(width: size.height, height: size.width) : size
        if lying.width < 1 || lying.height < 1 { lying = part.size }
        let turned = CGRect(origin: .zero, size: lying).applying(turn)
        let way = CGAffineTransform(translationX: -part.minX, y: -part.minY)
            .concatenating(CGAffineTransform(scaleX: lying.width / part.width, y: lying.height / part.height))
            .concatenating(turn)
            .concatenating(CGAffineTransform(translationX: -turned.minX, y: -turned.minY))
        // Clamped: otherwise the edges of what is stretched would become transparent.
        return whole.cropped(to: part).clampedToExtent().transformed(by: way)
            .cropped(to: CGRect(origin: .zero, size: turned.size))
    }
}

/// The two kinds of HDR: what the numbers of such a picture stand for. Phones record in HLG.
enum FilmLight: Int {
    case hlg, pq

    /// nil: an ordinary picture
    init?(of format: CMFormatDescription) {
        let key = kCMFormatDescriptionExtension_TransferFunction
        guard let curve = CMFormatDescriptionGetExtension(format, extensionKey: key) as? String else { return nil }
        if curve == kCMFormatDescriptionTransferFunction_ITU_R_2100_HLG as String {
            self = .hlg
        } else if curve == kCMFormatDescriptionTransferFunction_SMPTE_ST_2084_PQ as String {
            self = .pq
        } else {
            return nil
        }
    }

    /// The same as FromHdr in Shaders.hlsl, so that a video looks the same on Windows: white paper (203 nits) stays nearly
    /// white, what is brighter is squeezed in above it.
    private static let source = """
    #include <CoreImage/CoreImage.h>
    using namespace metal;

    [[ stitchable ]] float4 ordinary(coreimage::sample_t s, float kind) {
        float3 c = clamp(float3(s.rgb), float3(0.0f), float3(1.0f)), light;
        if (kind < 0.5f) {
            float3 dark = c * c / 3.0f, bright = (exp((c - 0.55991073f) / 0.17883277f) + 0.28466892f) / 12.0f;
            light = select(bright, dark, c <= float3(0.5f));
            float all = max(dot(light, float3(0.2627f, 0.6780f, 0.0593f)), 0.000001f);
            light *= pow(all, 0.2f) * (1000.0f / 203.0f);
        } else {
            float3 p = pow(c, float3(1.0f / 78.84375f));
            float3 q = max(p - 0.8359375f, float3(0.0f)) / (18.8515625f - 18.6875f * p);
            light = pow(q, float3(1.0f / 0.1593017578125f)) * (10000.0f / 203.0f);
        }
        light = max(float3(0.0f), float3(dot(light, float3(1.6605f, -0.5876f, -0.0728f)),
                                         dot(light, float3(-0.1246f, 1.1329f, -0.0083f)),
                                         dot(light, float3(-0.0182f, -0.1006f, 1.1187f))));
        float peak = max(light.r, max(light.g, light.b));
        if (peak > 0.7f) light *= (1.0f - 0.3f * exp((0.7f - peak) / 0.3f)) / peak;
        return float4(light, 1.0f);
    }
    """

    private static let kernel = try? CIKernel.kernels(withMetalString: source).first as? CIColorKernel

    /// nil: that cannot be drawn.
    func ordinary(_ buffer: CVPixelBuffer) -> CIImage? {
        // As they are in the file. What comes out is light, as Core Image works with it.
        let numbers = CIImage(cvPixelBuffer: buffer, options: [.colorSpace: NSNull()])
        return Self.kernel?.apply(extent: numbers.extent, arguments: [numbers, Float(rawValue)])
    }
}
