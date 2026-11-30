import CoreGraphics
import CoreText
import Foundation

// Generate an emulator-only, uncompressed SpriteFont asset from the app's
// font description using the host's Arial. The real XNA pipeline is separate.
struct FontDescription: Decodable {
    let face: String
    let size: Double
    let ranges: [[UInt32]]
}
let description = try JSONDecoder().decode(FontDescription.self, from: FileHandle.standardInput.readDataToEndOfFile())
let font = CTFontCreateWithName(description.face as CFString, description.size * 96.0 / 72.0, nil)
let characters = description.ranges.flatMap { ($0[0]...$0[1]).map { UnicodeScalar($0)! } }
let cell = max(32, Int(ceil(description.size * 96.0 / 72.0 * 1.5)))
let columns = 16
let width = columns * cell
let height = ((characters.count + columns - 1) / columns) * cell
let atlas = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8,
                      bytesPerRow: width * 4, space: CGColorSpaceCreateDeviceRGB(),
                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
atlas.setFillColor(red: 1, green: 1, blue: 1, alpha: 1)
let ascent = ceil(CTFontGetAscent(font))
let lineHeight = Int(ceil(CTFontGetAscent(font) + CTFontGetDescent(font)))
var advances: [Float] = []
for (i, scalar) in characters.enumerated() {
    var code = UniChar(scalar.value)
    var glyph: CGGlyph = 0
    CTFontGetGlyphsForCharacters(font, &code, &glyph, 1)
    var advance = CGSize.zero
    CTFontGetAdvancesForGlyphs(font, .horizontal, &glyph, &advance, 1)
    advances.append(Float(advance.width))
    var origin = CGPoint(x: (i % columns) * cell + 2, y: height - (i / columns) * cell)
    origin.y -= ascent
    CTFontDrawGlyphs(font, &glyph, &origin, 1, atlas)
}

var bytes = Data()
func number(_ value: Int) {
    var bits = Int32(value).littleEndian
    withUnsafeBytes(of: &bits) { bytes.append(contentsOf: $0) }
}
func real(_ value: Float) {
    var bits = value.bitPattern.littleEndian
    withUnsafeBytes(of: &bits) { bytes.append(contentsOf: $0) }
}
func varint(_ value: Int) {
    var rest = value
    while rest >= 128 {
        bytes.append(UInt8(rest & 127) | 128)
        rest >>= 7
    }
    bytes.append(UInt8(rest))
}
let readers = [
    "SpriteFontReader", "Texture2DReader",
    "ListReader`1[[Microsoft.Xna.Framework.Rectangle]]", "RectangleReader",
    "ListReader`1[[System.Char]]", "CharReader",
    "ListReader`1[[Microsoft.Xna.Framework.Vector3]]", "Vector3Reader"
]
varint(readers.count)
for reader in readers {
    let name = "Microsoft.Xna.Framework.Content." + reader
    varint(name.utf8.count)
    bytes.append(contentsOf: name.utf8)
    number(0)
}
varint(0)
varint(1)
varint(2)
for value in [0, width, height, 1, width * height * 4] { number(value) }
bytes.append(atlas.data!.assumingMemoryBound(to: UInt8.self), count: width * height * 4)
varint(3)
number(characters.count)
for i in characters.indices {
    for value in [(i % columns) * cell, (i / columns) * cell, min(cell, Int(ceil(advances[i])) + 4), lineHeight] {
        number(value)
    }
}
varint(3)
number(characters.count)
for _ in characters {
    for _ in 0..<4 { number(0) }
}
varint(5)
number(characters.count)
for scalar in characters { bytes.append(contentsOf: String(scalar).utf8) }
number(lineHeight)
real(0)
varint(7)
number(characters.count)
for advance in advances { real(0); real(0); real(advance) }
bytes.append(contentsOf: [1, 63])

var output = Data([88, 78, 66, 122, 5, 0])
var length = UInt32(bytes.count + 10).littleEndian
withUnsafeBytes(of: &length) { output.append(contentsOf: $0) }
output.append(bytes)
try output.write(to: URL(fileURLWithPath: CommandLine.arguments[1]))
