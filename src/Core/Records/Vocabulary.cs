using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>Who runs a source. The order is the order in which they are believed.</summary>
public enum SourceKind { Curated, Manufacturer, Retailer, Archive, BarcodeDb }

public enum Status { Current, Discontinued, SuspectedDiscontinued, Upcoming }

/// <summary>What a hobby supply is for. <c>taxonomy/categories.yaml</c> defines each word.</summary>
public enum Role { Colour, Primer, Varnish, Medium, Cleaner, Texture, Pigment, Applicator, Tool, Basing, Build }

/// <summary>What a value of a product rests on, from a person's decision down to nothing at all.</summary>
public enum Basis
{
    Override,
    Stated,
    /// <summary>The rule table of a source.</summary>
    Mapped,
    /// <summary>The rule table of the maker, which reads its codes and names.</summary>
    Code,
    PaintBarcode,
    PaintArchive,
    Lexicon,
    Classified,
    /// <summary>A setting that follows from the product's game.</summary>
    Derived,
    /// <summary>No game, but a rule names the setting.</summary>
    Setting,
    NotApplicable,
    Unknown,
}

/// <summary>What its maker sells a paint for, where that is not models and miniatures.</summary>
public enum MadeFor { Art, Craft, Fabric, Leather, Body, Print }

/// <summary>What people paint with a brand for models and miniatures.</summary>
public enum Hobby { Miniatures, ScaleModels, Railways }

/// <summary>Who tells whether a product is still sold.</summary>
public enum Witness
{
    Override,
    /// <summary>The maker sells it, or says that it does not any more.</summary>
    Maker,
    /// <summary>A shop sells it, and the maker's own does not say.</summary>
    Retailer,
    /// <summary>Nobody has it on sale who had it, or the maker has not.</summary>
    Dropped,
    /// <summary>It is known from archived pages alone.</summary>
    Archive,
    /// <summary>It is in the maker's list, and the edition it is a variant of is on sale.</summary>
    Edition,
    /// <summary>It is in a list of what exists, and nobody is known to sell it. Or a person saw it on a site that no source reads.</summary>
    Unverified,
}

/// <summary>What models are made of. Plastic of every kind is one, and so are the metals.</summary>
public enum Material { Plastic, Resin, Metal, Mdf }

public enum EanConfidence { Confirmed, Provisional, Conflicted }

/// <summary>How surely a colour was read. High: off an even surface. Medium: off a texture or a gradient, of which the middle colour was taken.</summary>
public enum Confidence { High, Medium }

public enum ContentsFrom { Stated, Description, Sku }

/// <summary>Why a paint has the status it has. Only paints of Games Workshop, or decided by hand, say so.</summary>
public enum StatusBasis { GwStorefront, AbsentFromGwStorefront, GwRegister, GwTrade, GwCodeMap, Superseded, Override }

/// <summary>
/// Where a colour comes from. <c>Standard</c>: the paint's name has the number of a colour standard. <c>Shop</c> and
/// <c>Community</c> are the word of others than the maker. <c>Estimate</c>: nobody shows the paint, so it has the colour of its cap
/// or of its namesake in another range. Any colour of the maker takes the place of these four.
/// </summary>
public enum HexBasis { Chart, GwTile, SvgFill, Override, Standard, Shop, Community, Estimate }

/// <summary>
/// Who says that a paint exists, where its maker's own word cannot be had: the maker's print in other hands, such as an
/// importer's list; a shop that states the maker's code or barcode; hobbyists who agree and did not copy one another; or, as
/// <c>Unconfirmed</c>, one hobby list alone or several that may have one origin.
/// </summary>
public enum StatedBy { MakerPrint, Shop, Community, Unconfirmed }

public enum Container { Dropper, Jar, Pot, Bottle, Spray, Tube, Tin, Marker, Pencil }

public enum Axis { Horizontal, Vertical }

/// <summary>What a gradient runs through: from a thin coat to a thick one, from the shadow of a sheen to its light, or through the hues that a paint shows from side to side.</summary>
public enum Shows { Thickness, Sheen, Shift }

/// <summary>
/// What a dried paint does besides having a colour. <c>Pearl</c>: a sheen of mica over a colour that stays. <c>ColourShift</c>: the
/// hue depends on where one looks from. <c>Chrome</c>: a mirror, always with <c>Metallic</c>. <c>Glitter</c>: flakes that one sees.
/// <c>Fluorescent</c>: brighter than a screen can show. <c>Glow</c>: shines in the dark.
/// </summary>
public enum Effect { Metallic, Chrome, Pearl, ColourShift, Glitter, Fluorescent, Glow }

/// <summary>How much of what is under it a paint lets through: the four steps that makers of artists' paint print.</summary>
public enum Opacity { Opaque, SemiOpaque, SemiTransparent, Transparent }

/// <summary>What changed when one release of a paint took the place of another.</summary>
public enum Succession { Relabel, Resize, Range }

public enum NameSource { Storefront, Trade, Archive }

public enum Tier { Close, Substitute }

/// <summary>How the reading of a source ended.</summary>
public enum ReadStatus { Ok, RateLimited, Blocked, OutOfTime, ContractViolation, Error }

/// <summary>Which of our names a site is asked under. Each says who we are. The first is for all sites that do not refuse it.</summary>
public enum UserAgent { Bot, Plain, Compatible }

/// <summary>How a page lists what a box holds: codes in running text, names line by line, or lines with both.</summary>
public enum ContentsStyle { Codes, Names, Lines }

/// <summary>Which catalog the rows of a source belong to.</summary>
public enum Catalog { Products, Paints }
