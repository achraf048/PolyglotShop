using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;

namespace PolyglotShop.Data;

public class DatabaseSeeder
{
    private readonly MongoDbContext _mongoContext;
    private readonly IUserRepository _userRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IProductRepository _productRepository;
    private readonly ICartRepository _cartRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IGraphSyncService _graphSyncService;
    private readonly ILogger<DatabaseSeeder> _logger;

    public DatabaseSeeder(
        MongoDbContext mongoContext,
        IUserRepository userRepository,
        ICategoryRepository categoryRepository,
        IProductRepository productRepository,
        ICartRepository cartRepository,
        IOrderRepository orderRepository,
        IGraphSyncService graphSyncService,
        ILogger<DatabaseSeeder> logger)
    {
        _mongoContext = mongoContext;
        _userRepository = userRepository;
        _categoryRepository = categoryRepository;
        _productRepository = productRepository;
        _cartRepository = cartRepository;
        _orderRepository = orderRepository;
        _graphSyncService = graphSyncService;
        _logger = logger;
    }

    public async Task SeedAndSyncAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("[Seeder] Starting idempotent MongoDB & Neo4j initialization...");

        await _mongoContext.EnsureIndexesAsync(ct);

        var seededNewRecords = false;

        // 1. Ensure Demo Users Exist (Admin + 4 Customers for rich multi-user graph topology)
        var userSpecs = new (string FullName, string Email, string Password, string Role, int DaysAgo)[]
        {
            ("System Administrator", "admin@shop.local", "Admin123!", UserRoles.Admin, 45),
            ("Sam Student", "student@shop.local", "Student123!", UserRoles.Customer, 30),
            ("Alex Rivera", "alex@shop.local", "Student123!", UserRoles.Customer, 25),
            ("Maya Chen", "maya@shop.local", "Student123!", UserRoles.Customer, 20),
            ("Liam Patel", "liam@shop.local", "Student123!", UserRoles.Customer, 15)
        };

        var usersByEmail = new Dictionary<string, User>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in userSpecs)
        {
            var existing = await _userRepository.GetByEmailAsync(spec.Email, ct);
            if (existing is null)
            {
                seededNewRecords = true;
                existing = await _userRepository.CreateAsync(new User
                {
                    FullName = spec.FullName,
                    Email = spec.Email,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(spec.Password),
                    Role = spec.Role,
                    CreatedAt = DateTime.UtcNow.AddDays(-spec.DaysAgo)
                }, ct);
                await _cartRepository.GetOrCreateByUserIdAsync(existing.Id, ct);
            }

            usersByEmail[spec.Email] = existing;
        }

        // 2. Ensure 10 Distinct Categories Exist
        var categorySpecs = new (string Name, string Description)[]
        {
            ("Laptops & Computing", "Ultrabooks, developer workstations, mini-PCs, and portable compute systems."),
            ("Smartphones & Tablets", "Flagship 5G phones, stylus-ready tablets, and mobile productivity devices."),
            ("Audio & Headphones", "Active noise-cancelling headphones, studio monitors, DACs, and USB microphones."),
            ("Smart Home & IoT", "Matter-ready hubs, ambient lighting, smart plugs, and home environmental sensors."),
            ("Gaming & Consoles", "Precision controllers, handheld consoles, racing wheels, and low-latency accessories."),
            ("Monitors & Displays", "4K IPS studio panels, ultrawide OLED monitors, and portable USB-C screens."),
            ("Keyboards & Peripherals", "Mechanical keyboards, ergonomic mice, USB-C docks, and aluminum desk accessories."),
            ("Cameras & Drones", "Mirrorless cameras, 4K action cams, creator gimbals, and compact aerial drones."),
            ("Networking & Storage", "Wi-Fi 7 mesh routers, 10GbE switches, NVMe enclosures, and home NAS servers."),
            ("Wearables & Fitness", "GPS smartwatches, recovery trackers, smart rings, and bone-conduction gear.")
        };

        var existingCategories = await _categoryRepository.GetAllAsync(ct);
        var categoryByName = existingCategories.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var spec in categorySpecs)
        {
            if (!categoryByName.ContainsKey(spec.Name))
            {
                seededNewRecords = true;
                var created = await _categoryRepository.CreateAsync(new Category
                {
                    Name = spec.Name,
                    Description = spec.Description
                }, ct);
                categoryByName[created.Name] = created;
            }
        }

        // 3. Ensure 100 Realistic Products Exist (10 per Category) & Auto-Upgrade Legacy SVG ImageUrls
        var productSpecs = GetSeedProductCatalog();
        var existingProducts = await _productRepository.GetAllAsync(activeOnly: false, ct);
        var productByName = existingProducts.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var upgradedImagesCount = 0;

        foreach (var spec in productSpecs)
        {
            if (productByName.TryGetValue(spec.Name, out var existingProd))
            {
                // One-time automatic migration: replace legacy local SVG placeholder paths with real photography URLs
                if (string.IsNullOrWhiteSpace(existingProd.ImageUrl) ||
                    existingProd.ImageUrl.StartsWith("/images/products/", StringComparison.OrdinalIgnoreCase))
                {
                    existingProd.ImageUrl = spec.ImageUrl;
                    await _productRepository.UpdateAsync(existingProd, ct);
                    upgradedImagesCount++;
                }

                continue;
            }

            if (!categoryByName.TryGetValue(spec.CategoryName, out var category))
            {
                continue;
            }

            seededNewRecords = true;
            var created = await _productRepository.CreateAsync(new Product
            {
                Name = spec.Name,
                Description = spec.Description,
                Price = spec.Price,
                Stock = spec.Stock,
                CategoryId = category.Id,
                ImageUrl = spec.ImageUrl,
                IsActive = true
            }, ct);
            productByName[created.Name] = created;
        }

        if (upgradedImagesCount > 0)
        {
            _logger.LogInformation("[Seeder] Upgraded ImageUrl to real photography for {Count} existing products.", upgradedImagesCount);
        }

        // 4. Seed Realistic Historical Multi-Item Orders Across All 10 Categories
        var currentOrderCount = await _orderRepository.CountAsync(ct);
        if (currentOrderCount < 10)
        {
            seededNewRecords = true;
            _logger.LogInformation("[Seeder] Seeding realistic multi-item orders across all 10 categories for Neo4j graph recommendations...");

            var student = usersByEmail["student@shop.local"];
            var alex = usersByEmail["alex@shop.local"];
            var maya = usersByEmail["maya@shop.local"];
            var liam = usersByEmail["liam@shop.local"];

            var orderBlueprints = new (User Buyer, int DaysAgo, string Status, string[] ProductNames)[]
            {
                (student, 22, OrderStatuses.Shipped, new[] { "DevBook Pro 14\" Ultrabook", "7-in-1 Aluminum USB-C Hub", "Adjustable Aluminum Laptop Stand" }),
                (alex,    20, OrderStatuses.Shipped, new[] { "DevBook Pro 14\" Ultrabook", "7-in-1 Aluminum USB-C Hub", "Tactile Mechanical Keyboard 75%" }),
                (maya,    19, OrderStatuses.Shipped, new[] { "DevBook Pro 14\" Ultrabook", "UltraSharp 27\" 4K USB-C Studio Monitor", "Precision Ergonomic Wireless Mouse" }),
                (liam,    18, OrderStatuses.Shipped, new[] { "Compact Mini-PC Workstation", "UltraSharp 27\" 4K USB-C Studio Monitor", "Tactile Mechanical Keyboard 75%", "4TB Thunderbolt 4 NVMe SSD" }),
                (student, 16, OrderStatuses.Paid,    new[] { "Tactile Mechanical Keyboard 75%", "Precision Ergonomic Wireless Mouse", "FocusPulse ANC Studio Headphones" }),
                (alex,    15, OrderStatuses.Shipped, new[] { "FocusPulse ANC Studio Headphones", "ClearVoice USB-C Podcast Microphone", "Desktop USB-C DAC & Headphone Amp" }),
                (maya,    14, OrderStatuses.Shipped, new[] { "AeroPhone 16 Pro 5G (256GB)", "MagCharge 3-in-1 Foldable Stand", "PulseTrack Titanium Smartwatch" }),
                (liam,    13, OrderStatuses.Paid,    new[] { "AeroPhone 16 Pro 5G (256GB)", "SlateTab Pro 12.9\" OLED Tablet", "Active Stylus Pen Gen-3" }),
                (student, 12, OrderStatuses.Shipped, new[] { "Matter Thread Smart Home Hub", "Adaptive RGBIC Desk Lightbar", "Smart Wi-Fi Energy Plug (4-Pack)" }),
                (maya,    11, OrderStatuses.Shipped, new[] { "Matter Thread Smart Home Hub", "AirSense Indoor CO2 & VOC Monitor", "Smart Thermostat Pro" }),
                (liam,    10, OrderStatuses.Shipped, new[] { "Nebula Handheld Gaming PC", "Hall-Effect Pro Wireless Controller", "Low-Latency 2.4GHz Gaming Earbuds" }),
                (alex,     9, OrderStatuses.Paid,    new[] { "Nebula Handheld Gaming PC", "34\" Curved QD-OLED Ultrawide Monitor", "Hall-Effect Pro Wireless Controller" }),
                (maya,     8, OrderStatuses.Shipped, new[] { "Lumina Full-Frame Mirrorless Camera", "3-Axis Carbon Camera Gimbal", "256GB CFexpress Type-B Memory Card" }),
                (liam,     7, OrderStatuses.Shipped, new[] { "SkyGlide Mini 4K Foldable Drone", "Lumina Full-Frame Mirrorless Camera", "4TB Thunderbolt 4 NVMe SSD" }),
                (student,  6, OrderStatuses.Paid,    new[] { "Tri-Band Wi-Fi 7 Mesh Router (2-Pack)", "4-Bay Home Lab NAS Enclosure", "8-Port 2.5GbE Managed Switch" }),
                (alex,     5, OrderStatuses.Pending, new[] { "4-Bay Home Lab NAS Enclosure", "4TB Thunderbolt 4 NVMe SSD", "Compact Mini-PC Workstation" }),
                (maya,     4, OrderStatuses.Shipped, new[] { "PulseTrack Titanium Smartwatch", "BioRing Sleep & Recovery Tracker", "OpenRun Bone-Conduction Sport Headphones" }),
                (student,  2, OrderStatuses.Pending, new[] { "34\" Curved QD-OLED Ultrawide Monitor", "Dual Gas-Spring Monitor Arm", "7-in-1 Aluminum USB-C Hub" })
            };

            foreach (var bp in orderBlueprints)
            {
                var items = new List<OrderItem>();
                foreach (var name in bp.ProductNames)
                {
                    if (productByName.TryGetValue(name, out var prod))
                    {
                        items.Add(new OrderItem
                        {
                            ProductId = prod.Id,
                            ProductName = prod.Name,
                            UnitPrice = prod.Price,
                            Quantity = 1
                        });
                    }
                }

                if (items.Count > 0)
                {
                    await _orderRepository.CreateAsync(new Order
                    {
                        UserId = bp.Buyer.Id,
                        OrderDate = DateTime.UtcNow.AddDays(-bp.DaysAgo),
                        Status = bp.Status,
                        Items = items,
                        TotalAmount = items.Sum(i => i.UnitPrice * i.Quantity)
                    }, ct);
                }
            }
        }

        // 5. Automatically Sync MongoDB -> Neo4j when fresh data was seeded or Neo4j counts lag behind MongoDB
        var graphStats = await _graphSyncService.GetGraphStatsAsync(ct);
        var mongoStats = await _mongoContext.GetStatsAsync(ct);

        if (seededNewRecords ||
            (graphStats.IsConnected && (graphStats.ProductNodes < mongoStats.ProductsCount || graphStats.TotalNodes == 0)))
        {
            await _graphSyncService.FullSyncFromMongoAsync(resetOrderDerivedEdges: true, ct);
        }
        else if (graphStats.IsConnected)
        {
            await _graphSyncService.EnsureConstraintsAsync(ct);
            _logger.LogInformation(
                "[Seeder] MongoDB ({MongoProducts} products) and Neo4j ({Nodes} nodes, {Rels} relationships) are synchronized.",
                mongoStats.ProductsCount, graphStats.TotalNodes, graphStats.TotalRelationships);
        }
        else
        {
            _logger.LogWarning(
                "[Seeder] Neo4j is currently unreachable ({Error}). Startup sync skipped; use Admin Dashboard 'Re-Sync' once Neo4j is running.",
                graphStats.ErrorMessage);
        }
    }

    private sealed record ProductSeedSpec(
        string CategoryName,
        string Name,
        string Description,
        decimal Price,
        int Stock,
        string ImageUrl);

    private static List<ProductSeedSpec> GetSeedProductCatalog()
    {
        const string q = "?auto=format&fit=crop&w=800&q=80";

        // Verified, category-accurate Unsplash product photography URLs
        const string laptop1 = "https://images.unsplash.com/photo-1593642632559-0c6d3fc62b89" + q;
        const string laptop2 = "https://images.unsplash.com/photo-1535957998253-26ae1ef29506" + q;
        const string laptop3 = "https://images.unsplash.com/photo-1498050108023-c5249f4df085" + q;
        const string laptop4 = "https://images.unsplash.com/photo-1444201716572-c60ec66d0494" + q;

        const string phone1 = "https://images.unsplash.com/photo-1697630725330-d4f458260399" + q;
        const string phone2 = "https://images.unsplash.com/photo-1573867015107-8c96c18da604" + q;
        const string phone3 = "https://images.unsplash.com/photo-1564050049628-1d56628e056e" + q;
        const string phone4 = "https://images.unsplash.com/photo-1643536767883-4c2783ac6a16" + q;
        const string phone5 = "https://images.unsplash.com/photo-1713492527322-471061e52516" + q;

        const string audio1 = "https://images.unsplash.com/photo-1505740420928-5e560c06d30e" + q;
        const string audio2 = "https://images.unsplash.com/photo-1662280804039-8708dd045d65" + q;
        const string audio3 = "https://images.unsplash.com/photo-1763822085725-0b065668d7b0" + q;
        const string audio4 = "https://images.unsplash.com/photo-1590658268037-6bf12165a8df" + q;
        const string audio5 = "https://images.unsplash.com/photo-1764557207226-bc72ae09ca43" + q;

        const string smart1 = "https://images.unsplash.com/photo-1518770660439-4636190af475" + q;
        const string smart2 = "https://images.unsplash.com/photo-1572569511254-d8f925fe2cbb" + q;
        const string smart3 = "https://images.unsplash.com/photo-1507473885765-e6ed057f782c" + q;

        const string gaming1 = "https://images.unsplash.com/photo-1664092815283-19c6196f5319" + q;
        const string gaming2 = "https://images.unsplash.com/photo-1774103249143-493bd0271e1d" + q;
        const string gaming3 = "https://images.unsplash.com/photo-1618384887929-16ec33fab9ef" + q;
        const string gaming4 = "https://images.unsplash.com/photo-1600271886742-f049cd451bba" + q;

        const string monitor1 = "https://images.unsplash.com/photo-1587831990711-23ca6441447b" + q;
        const string monitor2 = "https://images.unsplash.com/photo-1545665277-5937489579f2" + q;
        const string monitor3 = "https://images.unsplash.com/photo-1529767203443-a617595c8825" + q;

        const string periph1 = "https://images.unsplash.com/photo-1587829741301-dc798b83add3" + q;
        const string periph2 = "https://images.unsplash.com/photo-1615663245857-ac93bb7c39e7" + q;
        const string periph3 = "https://images.unsplash.com/photo-1636487658538-ce06868f2ff0" + q;
        const string periph4 = "https://images.unsplash.com/photo-1769143596694-568d3ac1d6b0" + q;

        const string camera1 = "https://images.unsplash.com/photo-1516035069371-29a1b244cc32" + q;
        const string camera2 = "https://images.unsplash.com/photo-1527977966376-1c8408f9f108" + q;
        const string camera3 = "https://images.unsplash.com/photo-1532989029401-439615f3d4b4" + q;
        const string camera4 = "https://images.unsplash.com/photo-1536408694549-4b95acc6e56d" + q;

        const string net1 = "https://images.unsplash.com/photo-1544197150-b99a580bb7a8" + q;
        const string net2 = "https://images.unsplash.com/photo-1597872200969-2b65d56bd16b" + q;
        const string net3 = "https://images.unsplash.com/photo-1506399558188-acca6f8cbf41" + q;
        const string net4 = "https://images.unsplash.com/photo-1564457461758-8ff96e439e83" + q;

        const string wear1 = "https://images.unsplash.com/photo-1523275335684-37898b6baf30" + q;
        const string wear2 = "https://images.unsplash.com/photo-1660844817855-3ecc7ef21f12" + q;
        const string wear3 = "https://images.unsplash.com/photo-1523170335258-f5ed11844a49" + q;

        return new List<ProductSeedSpec>
        {
            // ==================== 1. Laptops & Computing (10) ====================
            new("Laptops & Computing", "DevBook Pro 14\" Ultrabook", "CNC aluminum developer laptop with 16GB RAM, 512GB NVMe SSD, and 16-hour battery.", 1299.00m, 18, laptop1),
            new("Laptops & Computing", "DevBook Studio 16\" Creator", "High-wattage 16-inch workstation with 32GB unified memory and calibrated mini-LED panel.", 1899.00m, 7, laptop2),
            new("Laptops & Computing", "FeatherAir 13\" Student Laptop", "Ultra-light 1.1kg fanless notebook built for lectures, note-taking, and full-stack coursework.", 899.00m, 32, laptop4),
            new("Laptops & Computing", "Compact Mini-PC Workstation", "Whisper-quiet desktop cube ideal for running local containers and high-throughput builds.", 699.00m, 14, laptop3),
            new("Laptops & Computing", "LinuxBox Ryzen 9 Mini Server", "12-core bare-metal developer node with dual 2.5GbE LAN and dual Gen4 M.2 slots.", 849.00m, 9, laptop1),
            new("Laptops & Computing", "Convertible 2-in-1 TouchBook", "360-degree hinge touchscreen laptop with bundled magnetic stylus and backlit keyboard.", 1049.00m, 21, laptop2),
            new("Laptops & Computing", "Thunderbolt 4 eGPU Enclosure", "External aluminum graphics chassis with 650W power supply and 85W laptop charging.", 349.00m, 4, laptop3),
            new("Laptops & Computing", "ARM Cloud-Dev Ultrabook", "All-day 22-hour battery ARM laptop tuned for remote SSH, containers, and browser apps.", 999.00m, 25, laptop4),
            new("Laptops & Computing", "Dual-Screen Pro Coding Laptop", "Primary 14-inch OLED plus integrated secondary touch display for docs and terminal panes.", 1649.00m, 0, laptop1),
            new("Laptops & Computing", "Rugged Field Engineering Laptop", "MIL-STD rated magnesium-chassis notebook with spill-resistant keys and LTE modem.", 1499.00m, 6, laptop3),

            // ==================== 2. Smartphones & Tablets (10) ====================
            new("Smartphones & Tablets", "AeroPhone 16 Pro 5G (256GB)", "Titanium-frame flagship smartphone with 120Hz LTPO OLED display and triple 48MP optics.", 999.00m, 28, phone1),
            new("Smartphones & Tablets", "AeroPhone 16 Compact 5G", "One-handed 6.1-inch flagship with all-day battery, USB-C 10Gbps, and satellite SOS.", 749.00m, 34, phone2),
            new("Smartphones & Tablets", "PixelPure Android Developer Phone", "Unlocked bootloader-friendly smartphone with clean OS and 7 years of security updates.", 699.00m, 19, phone5),
            new("Smartphones & Tablets", "FoldCanvas Dual-Screen Phone", "Book-style foldable smartphone unfolding into a 7.6-inch split-screen productivity canvas.", 1599.00m, 5, phone1),
            new("Smartphones & Tablets", "SlateTab Pro 12.9\" OLED Tablet", "Tandem OLED creative tablet with desktop-class SoC and quad spatial speakers.", 1099.00m, 16, phone3),
            new("Smartphones & Tablets", "StudyPad Air 11\" Tablet", "Slim aluminum tablet tailored for PDF annotation, lectures, and digital whiteboarding.", 549.00m, 40, phone4),
            new("Smartphones & Tablets", "PaperInk 10.3\" E-Reader Slate", "Glare-free 300 PPI monochrome E-Ink tablet with distraction-free handwriting sync.", 429.00m, 12, phone5),
            new("Smartphones & Tablets", "Active Stylus Pen Gen-3", "Magnetic low-latency stylus with tilt sensitivity, haptic feedback, and wireless charging.", 119.00m, 48, phone3),
            new("Smartphones & Tablets", "MagCharge 3-in-1 Foldable Stand", "Qi2 15W travel charging dock for phone, smartwatch, and wireless earbuds.", 89.00m, 31, phone4),
            new("Smartphones & Tablets", "25,000mAh 140W GaN Power Bank", "Airline-safe fast-charging power bank with live wattage OLED telemetry screen.", 129.00m, 8, phone2),

            // ==================== 3. Audio & Headphones (10) ====================
            new("Audio & Headphones", "FocusPulse ANC Studio Headphones", "Over-ear hybrid active noise cancellation with 45-hour battery and multipoint Bluetooth.", 249.00m, 26, audio1),
            new("Audio & Headphones", "OpenStage Planar Audiophile Headphones", "Open-back planar magnetic reference headphones for critical mixing and acoustic detail.", 449.00m, 6, audio2),
            new("Audio & Headphones", "QuietPod Pro Wireless Earbuds", "Adaptive noise-cancelling in-ear buds with lossless audio codec and wireless case.", 189.00m, 44, audio4),
            new("Audio & Headphones", "ClearVoice USB-C Podcast Microphone", "Cardioid condenser desk microphone with zero-latency monitoring and tap-to-mute LED.", 89.00m, 29, audio5),
            new("Audio & Headphones", "Broadcast Dynamic XLR Microphone", "Studio-grade dynamic vocal microphone with built-in shock mount and pop shield.", 199.00m, 11, audio5),
            new("Audio & Headphones", "Desktop USB-C DAC & Headphone Amp", "Balanced 32-bit/384kHz desktop amplifier with precision analog volume potentiometer.", 159.00m, 15, audio3),
            new("Audio & Headphones", "StudioNear 4\" Active Monitor Pair", "Bi-amplified nearfield desktop speakers with acoustic room-tuning switches.", 279.00m, 13, audio2),
            new("Audio & Headphones", "Low-Profile Boom Microphone Arm", "All-metal hidden-cable desk boom arm engineered to sit cleanly below monitors.", 79.00m, 22, audio5),
            new("Audio & Headphones", "PocketField Portable Audio Recorder", "Dual-track 32-bit float recorder with dual XLR inputs for interviews and field capture.", 229.00m, 3, audio4),
            new("Audio & Headphones", "Acoustic Foam Studio Panel Kit (12-Pack)", "High-density beveled acoustic tiles reducing room echo for cleaner voice recordings.", 64.00m, 37, audio3),

            // ==================== 4. Smart Home & IoT (10) ====================
            new("Smart Home & IoT", "Matter Thread Smart Home Hub", "Local-first Thread border router bridging Zigbee, Matter, and HomeKit automations.", 119.00m, 24, smart2),
            new("Smart Home & IoT", "Adaptive RGBIC Desk Lightbar", "Asymmetric screen-mounted LED bar with wireless brightness & color-temp puck.", 74.00m, 36, smart3),
            new("Smart Home & IoT", "Smart Wi-Fi Energy Plug (4-Pack)", "Compact Matter smart outlets with real-time wattage tracking and scheduling.", 44.00m, 52, smart1),
            new("Smart Home & IoT", "AirSense Indoor CO2 & VOC Monitor", "E-Ink desktop air quality station measuring CO2, PM2.5, temperature, and humidity.", 139.00m, 17, smart2),
            new("Smart Home & IoT", "Smart Thermostat Pro", "Learning climate controller with remote room sensor and open local API support.", 189.00m, 14, smart1),
            new("Smart Home & IoT", "4K HDR Smart Video Doorbell", "Local microSD + encrypted stream doorbell with package detection and night vision.", 149.00m, 20, smart2),
            new("Smart Home & IoT", "Biometric Smart Deadbolt Lock", "Fingerprint, keypad, and NFC tap keyless entry lock with auto-relock sensor.", 219.00m, 9, smart1),
            new("Smart Home & IoT", "LiDAR Robot Vacuum & Mop", "Precision laser-mapped robotic floor cleaner with self-emptying dock.", 499.00m, 5, smart2),
            new("Smart Home & IoT", "Ambient Smart Floor Lamp", "Minimalist corner uplight syncing warm circadian tones throughout the workday.", 129.00m, 19, smart3),
            new("Smart Home & IoT", "mmWave Presence & Motion Sensor", "Ultra-fast millimeter-wave occupancy sensor that keeps lights on while you work silently.", 39.00m, 0, smart1),

            // ==================== 5. Gaming & Consoles (10) ====================
            new("Gaming & Consoles", "Nebula Handheld Gaming PC", "7-inch 120Hz OLED portable gaming console with 1TB SSD and Hall-effect thumbsticks.", 649.00m, 12, gaming3),
            new("Gaming & Consoles", "Hall-Effect Pro Wireless Controller", "Drift-free magnetic sticks, mechanical face buttons, and 1000Hz polling dongle.", 79.00m, 38, gaming1),
            new("Gaming & Consoles", "Low-Latency 2.4GHz Gaming Earbuds", "Dual-mode USB-C dongle + Bluetooth earbuds with 20ms ultra-low audio latency.", 129.00m, 23, gaming4),
            new("Gaming & Consoles", "4K60 HDR USB-C Capture Card", "Plug-and-play passthrough capture device for streaming consoles and camera feeds.", 159.00m, 16, gaming3),
            new("Gaming & Consoles", "Direct-Drive Sim Racing Wheel Base", "5.5Nm direct-drive force feedback steering wheel bundle with magnetic shift paddles.", 449.00m, 4, gaming2),
            new("Gaming & Consoles", "Spatial Surround Wireless Gaming Headset", "Lightweight memory-foam headset with detachable boom mic and 50-hour battery.", 169.00m, 27, gaming4),
            new("Gaming & Consoles", "15-Key LCD Stream Control Deck", "Customizable tactile macro pad with dynamic OLED keys for workflows and scenes.", 149.00m, 19, gaming3),
            new("Gaming & Consoles", "Ultralight 49g Esports Mouse", "8000Hz wireless sensor gaming mouse with PTFE skates and optical switches.", 119.00m, 30, gaming1),
            new("Gaming & Consoles", "All-Button Leverless Arcade Controller", "Tournament-grade acrylic fighting game controller with hot-swappable low-profile switches.", 189.00m, 7, gaming2),
            new("Gaming & Consoles", "XL Micro-Weave Speed Desk Mat", "900x400mm stitched-edge low-friction desk pad for consistent mouse glide.", 34.00m, 65, gaming4),

            // ==================== 6. Monitors & Displays (10) ====================
            new("Monitors & Displays", "UltraSharp 27\" 4K USB-C Studio Monitor", "Factory-calibrated 4K IPS display with 98% DCI-P3 coverage and 90W USB-C hub.", 549.00m, 18, monitor1),
            new("Monitors & Displays", "34\" Curved QD-OLED Ultrawide Monitor", "3440x1440 175Hz quantum-dot OLED display with infinite contrast and KVM switch.", 899.00m, 9, monitor3),
            new("Monitors & Displays", "32\" 6K Retina Reference Display", "High-PPI 6016x3384 matte nano-texture monitor crafted for code clarity and design.", 1599.00m, 3, monitor2),
            new("Monitors & Displays", "27\" 240Hz Fast-IPS Gaming Monitor", "1440p 1ms response display with adaptive sync and height-adjustable stand.", 379.00m, 22, monitor1),
            new("Monitors & Displays", "15.6\" Portable 1080p OLED USB-C Monitor", "Single-cable travel second screen with magnetic kickstand and protective folio.", 269.00m, 25, monitor2),
            new("Monitors & Displays", "28\" 16:18 Vertical Dual-Stack Coding Monitor", "Tall square-aspect display built for side-by-side logs, IDEs, and terminal windows.", 629.00m, 11, monitor3),
            new("Monitors & Displays", "Dual Gas-Spring Monitor Arm", "Heavy-duty aluminum VESA desk mount supporting dual displays up to 34 inches.", 119.00m, 33, monitor1),
            new("Monitors & Displays", "Hardware Display Colorimeter Pro", "USB-C optical sensor for accurate ICC color profile calibration across monitors.", 199.00m, 8, monitor2),
            new("Monitors & Displays", "49\" Super-Ultrawide 32:9 Productivity Display", "Replaces two 27-inch monitors seamlessly with integrated Ethernet and USB-C PD.", 1199.00m, 5, monitor3),
            new("Monitors & Displays", "24\" Compact Full-HD IPS Desk Monitor", "Clean bezel-less secondary reference monitor with pivot portrait rotation.", 179.00m, 41, monitor1),

            // ==================== 7. Keyboards & Peripherals (10) ====================
            new("Keyboards & Peripherals", "Tactile Mechanical Keyboard 75%", "Hot-swappable wireless aluminum keyboard with gasket mount and tactile brown switches.", 119.99m, 35, periph1),
            new("Keyboards & Peripherals", "Split Ergonomic Columnar Keyboard", "QMK/VIA programmable split mechanical keyboard engineered for wrist comfort.", 229.00m, 10, periph3),
            new("Keyboards & Peripherals", "Low-Profile Wireless Aluminum Keyboard", "Ultra-thin mechanical travel keyboard with tri-mode Bluetooth 5.3 and Mac/Win keys.", 109.00m, 28, periph1),
            new("Keyboards & Peripherals", "Precision Ergonomic Wireless Mouse", "Multi-device Bluetooth mouse with electromagnetic free-spin scroll wheel and silent clicks.", 79.50m, 42, periph2),
            new("Keyboards & Peripherals", "Vertical Comfort Trackball Mouse", "Thumb-operated ergonomic wireless trackball minimizing forearm strain.", 69.00m, 19, periph2),
            new("Keyboards & Peripherals", "7-in-1 Aluminum USB-C Hub", "4K60 HDMI, 100W Power Delivery pass-through, Gigabit Ethernet, and dual USB 3.2 ports.", 54.00m, 50, periph4),
            new("Keyboards & Peripherals", "14-Port Thunderbolt 4 Desktop Dock", "Single-cable dual-4K dock with 2.5GbE, SD UHS-II reader, and 96W host charging.", 249.00m, 14, periph4),
            new("Keyboards & Peripherals", "Adjustable Aluminum Laptop Stand", "Foldable ventilated aluminum stand elevating screen ergonomics during coding sessions.", 39.99m, 34, periph3),
            new("Keyboards & Peripherals", "4K HDR Autofocus USB-C Webcam", "Sony STARVIS sensor webcam with dual noise-cancelling mics and privacy shutter.", 139.00m, 21, periph4),
            new("Keyboards & Peripherals", "140W 4-Port GaN Desktop Charger", "Compact multi-port USB-C wall & desk charger powering two laptops simultaneously.", 89.00m, 6, periph3),

            // ==================== 8. Cameras & Drones (10) ====================
            new("Cameras & Drones", "Lumina Full-Frame Mirrorless Camera", "33MP full-frame sensor body with 4K60 10-bit video and 5-axis in-body stabilization.", 1799.00m, 8, camera1),
            new("Cameras & Drones", "CreatorPocket APS-C Vlog Camera", "Compact flip-screen mirrorless camera with fast eye-tracking autofocus and USB webcam mode.", 749.00m, 17, camera1),
            new("Cameras & Drones", "ActionPro 4K120 Waterproof Camera", "Rugged dual-screen action camera with horizon-lock stabilization up to 18m depth.", 349.00m, 26, camera4),
            new("Cameras & Drones", "SkyGlide Mini 4K Foldable Drone", "Sub-249g 4K60 HDR drone with obstacle sensing and 38-minute intelligent flight battery.", 599.00m, 11, camera2),
            new("Cameras & Drones", "CineFPV 4K Ducted Indoor Drone", "Safe cinewhoop FPV drone with stabilized wide-angle sensor for smooth fly-through shots.", 479.00m, 5, camera3),
            new("Cameras & Drones", "35mm f/1.8 Prime Mirrorless Lens", "Lightweight fast-aperture prime lens delivering crisp portraits and low-light clarity.", 429.00m, 14, camera1),
            new("Cameras & Drones", "3-Axis Carbon Camera Gimbal", "Motorized carbon-fiber stabilizer supporting mirrorless rigs up to 3kg with OLED menu.", 329.00m, 13, camera3),
            new("Cameras & Drones", "Carbon Fiber Travel Tripod", "Ultra-compact 1.2kg quick-lock tripod with precision fluid ball head.", 199.00m, 20, camera4),
            new("Cameras & Drones", "Bi-Color 60W Portable COB Studio Light", "CRI 97+ pocket LED key light with Bowens mini-softbox for video and photography.", 149.00m, 18, camera1),
            new("Cameras & Drones", "256GB CFexpress Type-B Memory Card", "1700MB/s read & 1400MB/s sustained write storage card for RAW 4K/8K capture.", 139.00m, 29, camera2),

            // ==================== 9. Networking & Storage (10) ====================
            new("Networking & Storage", "Tri-Band Wi-Fi 7 Mesh Router (2-Pack)", "Multi-gigabit 6GHz whole-home mesh system with dual 10GbE WAN/LAN backhaul ports.", 449.00m, 15, net1),
            new("Networking & Storage", "Compact Wi-Fi 6E Travel Router", "Pocket OpenWrt-powered VPN router with WireGuard support and USB-C power.", 89.00m, 33, net1),
            new("Networking & Storage", "8-Port 2.5GbE Managed Switch", "Fanless metal desktop switch with VLAN tagging, link aggregation, and 10G SFP+ uplink.", 129.00m, 22, net4),
            new("Networking & Storage", "4-Bay Home Lab NAS Enclosure", "Quad-bay network storage server with dual NVMe cache slots and container support.", 499.00m, 9, net3),
            new("Networking & Storage", "4TB Thunderbolt 4 NVMe SSD", "Rugged pocket solid-state drive sustaining 3100MB/s transfers for large datasets.", 329.00m, 19, net2),
            new("Networking & Storage", "2TB PCIe Gen4 Internal NVMe SSD", "7400MB/s M.2 2280 internal drive with graphene heat spreader for laptops and desktops.", 149.00m, 41, net2),
            new("Networking & Storage", "Tool-Free 40Gbps USB4 NVMe Enclosure", "Finned CNC aluminum M.2 enclosure turning any spare NVMe drive into portable storage.", 69.00m, 36, net2),
            new("Networking & Storage", "16TB Enterprise NAS Hard Drive", "7200 RPM helium-filled CMR drive rated for 24/7 multi-bay RAID arrays.", 289.00m, 7, net3),
            new("Networking & Storage", "1500VA Pure Sine Wave UPS Battery", "Uninterruptible power backup protecting workstations and NAS servers from outages.", 219.00m, 12, net4),
            new("Networking & Storage", "Cat8 Braided 40Gbps Ethernet Kit (5-Pack)", "Shielded gold-plated patch cables for zero-interference rack and desk wiring.", 39.00m, 0, net4),

            // ==================== 10. Wearables & Fitness (10) ====================
            new("Wearables & Fitness", "PulseTrack Titanium Smartwatch", "Dual-frequency GPS sapphire-glass watch with 14-day battery and ECG sensor.", 399.00m, 20, wear1),
            new("Wearables & Fitness", "BioRing Sleep & Recovery Tracker", "Featherweight titanium smart ring tracking HRV, sleep stages, and readiness score.", 299.00m, 14, wear2),
            new("Wearables & Fitness", "ActiveBand AMOLED Fitness Tracker", "Slim 5ATM waterproof activity band with blood-oxygen monitoring and 18-day battery.", 79.00m, 46, wear3),
            new("Wearables & Fitness", "OpenRun Bone-Conduction Sport Headphones", "IP68 open-ear titanium running headphones keeping situational awareness intact.", 139.00m, 27, wear2),
            new("Wearables & Fitness", "Precision Chest-Strap Heart Rate Monitor", "ANT+ and dual-Bluetooth optical/ECG chest sensor for interval training accuracy.", 89.00m, 24, wear1),
            new("Wearables & Fitness", "Smart Body Composition Wi-Fi Scale", "ITO tempered-glass scale syncing weight, muscle mass, and BMI over Wi-Fi.", 99.00m, 18, wear3),
            new("Wearables & Fitness", "Pocket Percussion Recovery Massager", "Quiet brushless deep-tissue massage gun with 4 silicone heads and USB-C charging.", 149.00m, 15, wear2),
            new("Wearables & Fitness", "GPS Cycling Computer Pro", "Sunlight-readable turn-by-turn bike computer with radar and power-meter support.", 279.00m, 6, wear1),
            new("Wearables & Fitness", "Smart Hydration Insulated Bottle", "LED reminder cap and Bluetooth intake tracker keeping daily hydration consistent.", 64.00m, 31, wear3),
            new("Wearables & Fitness", "AR Lightweight Micro-OLED Smart Glasses", "130-inch virtual private screen glasses plugging directly into USB-C laptops and phones.", 379.00m, 4, wear2)
        };
    }
}
