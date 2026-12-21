namespace AstroneerTrainer.Engine;

public sealed record SpawnCatalogEntry(string DisplayName, string ItemTypeClass, string Category)
{
    public override string ToString() => DisplayName;
}

public static class CatalogData
{
    public static IReadOnlyList<SpawnCatalogEntry> Resources { get; } =
    [
        // Doğal Kaynaklar (Raw)
        new("Bileşik (Compound)", "Compound_C", "Doğal"),
        new("Reçine (Resin)", "Resin_C", "Doğal"),
        new("Organik (Organic)", "Organic_C", "Doğal"),
        new("Kil (Clay)", "Clay_C", "Doğal"),
        new("Kuvars (Quartz)", "Quartz_C", "Doğal"),
        new("Grafit (Graphite)", "Graphite_C", "Doğal"),
        new("Amonyum (Ammonium)", "Ammonium_C", "Doğal"),
        new("Laterit (Laterite)", "Laterite_C", "Doğal"),
        new("Malakit (Malachite)", "Malachite_C", "Doğal"),
        new("Sfalerit (Sphalerite)", "Sphalerite_C", "Doğal"),
        new("Volframit (Wolframite)", "Wolframite_C", "Doğal"),
        new("Hematit (Hematite)", "Hematite_C", "Doğal"),
        new("Titanit (Titanite)", "Titanite_C", "Doğal"),
        new("Lityum (Lithium)", "Lithium_C", "Doğal"),
        new("Astronyum (Astronium)", "Astronium_C", "Doğal"),
        new("EXO Çipi (EXO Chip)", "EXO_Chip_IT_C", "Özel"),

        // İşlenmiş (Refined)
        new("Karbon (Carbon)", "Carbon_C", "İşlenmiş"),
        new("Seramik (Ceramic)", "Ceramic_C", "İşlenmiş"),
        new("Cam (Glass)", "Glass_C", "İşlenmiş"),
        new("Alüminyum (Aluminum)", "Aluminum_C", "İşlenmiş"),
        new("Bakır (Copper)", "Copper_C", "İşlenmiş"),
        new("Çinko (Zinc)", "Zinc_C", "İşlenmiş"),
        new("Tungsten (Tungsten)", "Tungsten_C", "İşlenmiş"),
        new("Demir (Iron)", "Iron_C", "İşlenmiş"),
        new("Titanyum (Titanium)", "Titanium_C", "İşlenmiş"),

        // Bileşik / Kompozit (Composite)
        new("Plastik (Plastic)", "Plastic_C", "Kompozit"),
        new("Kauçuk (Rubber)", "Rubber_C", "Kompozit"),
        new("Alüminyum Alaşımı (Aluminum Alloy)", "AluminumAlloy_C", "Kompozit"),
        new("Tungsten Karbür (Tungsten Carbide)", "TungstenCarbide_C", "Kompozit"),
        new("Silikon (Silicone)", "Silicone_C", "Kompozit"),
        new("Patlayıcı Toz (Explosive Powder)", "ExplosivePowder_C", "Kompozit"),
        new("Çelik (Steel)", "Steel_C", "Kompozit"),
        new("Titanyum Alaşımı (Titanium Alloy)", "TitaniumAlloy_C", "Kompozit"),
        new("Grafen (Graphene)", "Graphene_C", "Kompozit"),
        new("Elmas (Diamond)", "Diamond_C", "Kompozit"),
        new("Nanokarbon Alaşımı (Nanocarbon Alloy)", "NanocarbonAlloy_C", "Kompozit"),
        new("Hidrazin Yakıt (Hydrazine)", "Fuel_C", "Yakıt"),

        // Gazlar (Atmospheric Gases)
        new("Hidrojen Gazı (Hydrogen)", "Hydrogen_C", "Gaz"),
        new("Azot Gazı (Nitrogen)", "Nitrogen_C", "Gaz"),
        new("Argon Gazı (Argon)", "Argon_C", "Gaz"),
        new("Metan Gazı (Methane)", "Methane_C", "Gaz"),
        new("Kükürt Gazı (Sulfur)", "Sulfur_C", "Gaz"),
        new("Helyum Gazı (Helium)", "Helium_C", "Gaz"),
    ];

    public static IReadOnlyList<SpawnCatalogEntry> Items { get; } =
    [
        // Sırt Çantası & Keşif
        new("Hidrazin Jetpack (Hydrazine Jetpack)", "HydrazineJetpack_IT_C", "Keşif"),
        new("Hoverboard (Uçan Kaykay)", "Hoverboard_IT_C", "Keşif"),
        new("Taşınabilir Oksijenatör (Portable Oxygenator)", "Oxygenator_T1_C", "Keşif"),
        new("Bağ Demeti (Tether Bundle)", "TetherBundle_C", "Keşif"),
        new("Küçük Oksijen Tankı (Oxygen Tank)", "Oxygen_Tank_Small_C", "Keşif"),
        new("Çalışma Lambası (Worklight)", "WorkLight_C", "Keşif"),
        new("Paketleyici (Packager)", "Repackager_T1_C", "Keşif"),
        new("Dinamit (Dynamite)", "Dynamite_C", "Keşif"),
        new("İşaret Fişeği (Beacon)", "Beacon_C", "Keşif"),
        new("Katı Yakıtlı Zıplama Jeti (Jump Jet)", "ConsumableJumpjet_IT_C", "Keşif"),

        // Arazi Aracı Modları
        new("Matkap Modu 3 (Drill Mod 3)", "Augment_HardTerrain_3_C", "Arazi Modu"),
        new("Hızlandırma Modu (Boost Mod)", "Augment_PerformanceBoost_C", "Arazi Modu"),
        new("Geniş Mod (Wide Mod)", "Augment_BroadBrush_C", "Arazi Modu"),
        new("Hizalama Modu (Alignment Mod)", "Augment_FixedAlignment_C", "Arazi Modu"),
        new("İnhibitör Modu (Inhibitor Mod)", "Augment_Inhibitor_C", "Arazi Modu"),

        // Güç & Batarya
        new("QT-RTG (Küçük Sonsuz Güç)", "RTG_T1_IT_C", "Güç"),
        new("RTG (Orta Sonsuz Güç)", "RTG_T2_C", "Güç"),
        new("Küçük Batarya (Small Battery)", "Battery_C", "Güç"),
        new("Orta Batarya (Medium Battery)", "Battery_Large_C", "Güç"),
        new("Büyük Batarya (Large Battery)", "Battery_RealLarge_C", "Güç"),
        new("Güneş Paneli Dizisi (Solar Array XL)", "Solar_Array_T4_C", "Güç"),
        new("XL Rüzgar Türbini (XL Wind Turbine)", "Wind_XL_IT_C", "Güç"),

        // Depolama & Silo & Kanister
        new("Orta Depolama Silosu (24 Slot)", "Storage_Tall_T2_T1x24_IT_C", "Depolama"),
        new("Büyük Depolama Silosu B (12 T2 Slot)", "Storage_Tall_T3_T2x12_IT_C", "Depolama"),
        new("Orta Kaynak Kanisteri (32 Birim)", "MediumResourceCanister_IT_C", "Depolama"),
        new("Büyük Kaynak Kanisteri (400 Birim)", "LargeResourceCanister_IT_C", "Depolama"),
        new("Orta Gaz Kanisteri (Medium Gas Canister)", "MediumGasCanister_IT_C", "Depolama"),
        new("Büyük Gaz Kanisteri (Large Gas Canister)", "LargeGasCanister_IT_C", "Depolama"),

        // Üretim & Otomasyon
        new("Otomatik Kol (Auto Arm)", "AutoCraneMedium_IT_C", "Makine"),
        new("Otomatik Çıkarıcı (Auto Extractor)", "ResourceExtractorLarge_IT_C", "Makine"),
        new("Eritme Fırını (Smelting Furnace)", "Smelter_C", "Makine"),
        new("Kimya Laboratuvarı (Chemistry Lab)", "ResourceCombiner_IT_C", "Makine"),
        new("Atmosfer Yoğunlaştırıcı (Atmospheric Condenser)", "AtmosphericCondenser_C", "Makine"),
        new("Toprak Santrifüjü (Soil Centrifuge)", "MineralExtractor_C", "Makine"),
        new("Araştırma Odası (Research Chamber)", "Research_Station_C", "Makine"),
        new("Takas Platformu (Trade Platform)", "Trade_Module_C", "Makine"),
        new("Saha Barınağı (Field Shelter)", "Shelter_T2_IT_C", "Makine"),
        new("Büyük Yazıcı (Large Printer)", "BreadboardPrinter_T3_C", "Makine"),

        // Araçlar & Roketler
        new("VTOL (Uçan Araç)", "VTOL_IT_C", "Araç"),
        new("Büyük Gezici (Large Rover)", "Rover_XL_C", "Araç"),
        new("Traktör (Tractor)", "RoverT2_C", "Araç"),
        new("Büyük Mekik (Large Shuttle)", "Shuttle_Large_C", "Araç"),
        new("Hidrazin İtici (Hydrazine Thruster)", "Thruster_C", "Araç"),
        new("Araç Matkabı 3 (Drill Strength 3)", "DrillHead_T2_Strength_3_C", "Araç"),
        new("Yol Döşeyici (Paver)", "Paver_T2_IT_C", "Araç"),
        new("Tren Motoru (Rail Engine)", "RailCar_Engine_ItemType_C", "Araç"),
    ];
}
