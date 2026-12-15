import Foundation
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
    /// nil: the decoder knows how far the numbers go.
    let range: FilmRange?

    /// - transform: of the track, where y grows downwards
    init(size: CGSize, transform: CGAffineTransform, light: FilmLight?, range: FilmRange? = nil) {
        func sign(_ value: CGFloat) -> CGFloat { value < 0 ? -1 : 1 }
        self.size = size
        self.light = light
        self.range = range
        turn = abs(transform.b) > abs(transform.a)
            ? CGAffineTransform(a: 0, b: -sign(transform.b), c: -sign(transform.c), d: 0, tx: 0, ty: 0)
            : CGAffineTransform(a: sign(transform.a), b: 0, c: 0, d: sign(transform.d), tx: 0, ty: 0)
    }

    func picture(in buffer: CVPixelBuffer) -> CIImage {
        // Not told sRGB here, for the same reason as in KadrajCompositor: the labels say so.
        let whole = light?.ordinary(buffer) ?? range?.taken(buffer) ?? CIImage(cvPixelBuffer: buffer)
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

/// A film whose numbers go from 0 to 255, although only its file says so, not its pictures. macOS goes by the pictures and
/// takes 16 for black and 235 for white; Windows takes the numbers as they are if either says so.
struct FilmRange {
    /// Shares of red and blue in the light, by the matrix of the film
    private let red: CGFloat, blue: CGFloat

    /// nil: the file does not say so, or it is HDR.
    init?(of format: CMFormatDescription) {
        let labels = CMFormatDescriptionGetExtensions(format) as? [String: Any] ?? [:]
        guard FilmLight(of: format) == nil, Self.isFull(labels) else { return nil }
        // As CompositionBuilder.relabel decides it
        let matrix = labels[kCMFormatDescriptionExtension_YCbCrMatrix as String] as? String
        if matrix == kCMFormatDescriptionYCbCrMatrix_ITU_R_2020 as String {
            red = 0.2627
            blue = 0.0593
        } else if matrix == kCMFormatDescriptionYCbCrMatrix_ITU_R_601_4 as String
                    || matrix == nil && CMVideoFormatDescriptionGetDimensions(format).height <= 576 {
            red = 0.299
            blue = 0.114
        } else {
            red = 0.2126
            blue = 0.0722
        }
    }

    /// MP4 and MOV files can say it outside of the pictures, in their description of them.
    static func isFull(_ labels: [String: Any]) -> Bool {
        let verbatim = labels[kCMFormatDescriptionExtension_VerbatimISOSampleEntry as String]
            ?? labels[kCMFormatDescriptionExtension_VerbatimSampleDescription as String]
        guard let entry = verbatim as? Data, let label = entry.range(of: Data("colrnclx".utf8)) else { return false }
        // Behind three numbers of two bytes each
        return (entry[label.upperBound...].dropFirst(6).first ?? 0) >= 128
    }

    /// The picture as its numbers mean it. nil: the decoder knew it already, because the pictures say it, too; it tells by
    /// the kind of picture it hands over (KadrajNumbersCompositor lets it choose).
    func taken(_ buffer: CVPixelBuffer) -> CIImage? {
        let kind = CVPixelBufferGetPixelFormatType(buffer)
        guard kind == kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange || kind == kCVPixelFormatType_420YpCbCr10BiPlanarVideoRange
        else { return nil }
        // Core Image takes them for 16 ... 235 for the light and 16 ... 240 for the colour. Undone in numbers, as they are in
        // the file; the same as read_as in film_test.
        let numbers = CIImage(cvPixelBuffer: buffer, options: [.colorSpace: NSNull()])
        let green = 1 - red - blue, colour: CGFloat = 224.0 / 255, less: CGFloat = 5.0 / 255, black: CGFloat = 16.0 / 255
        let parameters: [String: Any] = [
            "inputRVector": CIVector(x: colour - less * red, y: -less * green, z: -less * blue, w: 0),
            "inputGVector": CIVector(x: -less * red, y: colour - less * green, z: -less * blue, w: 0),
            "inputBVector": CIVector(x: -less * red, y: -less * green, z: colour - less * blue, w: 0),
            "inputAVector": CIVector(x: 0, y: 0, z: 0, w: 1),
            "inputBiasVector": CIVector(x: black, y: black, z: black, w: 0),
        ]
        // The labels say sRGB, see CompositionBuilder.relabel.
        return numbers.applyingFilter("CIColorMatrix", parameters: parameters).matchedToWorkingSpace(from: RenderContext.sRGB)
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
