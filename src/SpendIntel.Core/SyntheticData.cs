namespace SpendIntel.Core;

public sealed record Dataset(
    IReadOnlyList<LabelledNarration> Train,
    IReadOnlyList<LabelledNarration> Validation,
    IReadOnlyList<LabelledNarration> TestSeenMerchants,
    IReadOnlyList<LabelledNarration> TestUnseenMerchants);

/// <summary>
/// Generates labelled bank narrations in the formats Indian banks print (UPI, POS, NEFT, ACH...).
/// The data is synthetic on purpose: real statements are private and cannot live in a public repo.
/// </summary>
public static class SyntheticData
{
    private enum Template { Upi, UpiLong, Pos, Neft, Imps, AchDebit, Nach, BillPay, NetBanking, SalaryCredit }

    private sealed record Spec(decimal Min, decimal Max, Direction Direction, Template[] Templates, string[] Merchants);

    private static readonly Template[] Everyday = [Template.Upi, Template.Upi, Template.UpiLong, Template.Pos, Template.Pos, Template.NetBanking];
    private static readonly Template[] Bills = [Template.Upi, Template.UpiLong, Template.BillPay, Template.BillPay, Template.AchDebit, Template.NetBanking];
    private static readonly Template[] Mandates = [Template.AchDebit, Template.AchDebit, Template.Nach, Template.Nach, Template.Upi, Template.Neft];
    private static readonly Template[] Transfers = [Template.Upi, Template.UpiLong, Template.Imps, Template.Neft];

    private static readonly Dictionary<string, Spec> Specs = new()
    {
        ["Food"] = new(80, 2500, Direction.Debit, Everyday,
        [
            "Swiggy", "Zomato", "Dominos Pizza", "McDonalds", "KFC", "Starbucks Coffee", "Cafe Coffee Day",
            "Adyar Ananda Bhavan", "Saravana Bhavan", "Anjappar Chettinad Restaurant", "Behrouz Biryani",
            "Sri Krishna Sweets", "Haldirams", "Burger King", "Pizza Hut", "Subway", "Chai Point",
            "Thalappakatti Biryani", "Sangeetha Veg Restaurant", "Barbeque Nation", "Wow Momo", "EatSure",
            "Murugan Idli Shop", "Hot Chips", "Third Wave Coffee", "Junior Kuppanna", "Ibaco Ice Cream",
            "Paradise Biryani", "Bikanervala", "Faasos", "Iyengar Bakery", "Hotel Annapoorna",
        ]),
        ["Transport"] = new(30, 3500, Direction.Debit, Everyday,
        [
            "Uber India", "Ola Cabs", "Rapido", "IRCTC", "HPCL Petrol Pump", "Indian Oil", "Bharat Petroleum",
            "Chennai Metro Rail", "NETC FASTag", "RedBus", "Namma Yatri", "IndiGo Airlines", "Air India",
            "MakeMyTrip", "Shell Fuel Station", "BMTC Bus", "Bangalore Metro BMRCL", "Park Plus Parking",
            "SETC Bus Booking", "AbhiBus", "Yulu Bikes", "Nayara Energy Fuels", "KSRTC", "BluSmart Cabs",
            "Quick Ride", "ConfirmTkt", "Goibibo Flights", "TNSTC", "Jio BP Fuel", "Toll Plaza NHAI",
            "Sri Murugan Travels", "KPN Travels",
        ]),
        ["Rent"] = new(6000, 45000, Direction.Debit, Transfers,
        [
            "NoBroker Rent Pay", "CRED Rent Pay", "RedGiraffe Rent", "Housing Pay Rent", "MagicBricks Rent",
            "House Rent Ramesh Kumar", "Rent Lakshmi Narayanan", "Monthly Rent Suresh Babu", "PG Rent Sri Sai Mens PG",
            "Stanza Living", "Zolo Stays", "Colive", "Nestaway", "Flat Rent Priya Raman", "Room Rent Karthik",
            "House Owner Rent Meena", "Landlord Venkatesh", "Rent Agreement Anand", "Apartment Rent Vijay Kumar",
            "PG Accommodation Annai", "Hostel Rent Sri Balaji", "Rent Payment Mohammed Ali", "House Lease Ganesh",
            "Rent Deepa Krishnan", "Your Space Hostel", "Rental Payment Arun Prakash", "Home Rent Sundar",
            "Rent Transfer Kavitha", "Phonepe Rent Payment", "Paytm Rent Payment",
        ]),
        ["Utilities"] = new(150, 6000, Direction.Debit, Bills,
        [
            "TNEB TANGEDCO", "BESCOM", "Airtel Postpaid", "Jio Prepaid Recharge", "Vodafone Idea", "BSNL",
            "ACT Fibernet", "Tata Play DTH", "Indane Gas", "HP Gas", "Bharat Gas", "Chennai Metro Water CMWSSB",
            "BWSSB Water Bill", "Adani Electricity", "Tata Power", "Hathway Broadband", "Airtel Xstream Fiber",
            "JioFiber", "Sun Direct DTH", "Dish TV", "MSEDCL Mahavitaran", "Mahanagar Gas", "Indraprastha Gas",
            "Excitel Broadband", "BBPS Electricity Bill", "Torrent Power", "KSEB", "Property Tax Corporation",
            "Mobile Recharge Vi", "Piped Gas Bill", "Kerala Water Authority", "YOU Broadband",
        ]),
        ["Shopping"] = new(150, 15000, Direction.Debit, Everyday,
        [
            "Amazon", "Flipkart", "Myntra", "Ajio", "Meesho", "Nykaa", "BigBasket", "Blinkit", "Zepto", "DMart",
            "Reliance Smart", "Reliance Trends", "Croma", "Decathlon", "IKEA", "Lifestyle", "Westside",
            "Pantaloons", "Max Fashion", "Tanishq", "Pothys", "Saravana Stores", "Nilgiris Supermarket",
            "More Supermarket", "Spencers Retail", "Lenskart", "FirstCry", "JioMart", "Chennai Silks",
            "Vijay Sales", "Poorvika Mobiles", "Sri Kannan Departmental Store",
        ]),
        ["Health"] = new(100, 12000, Direction.Debit, Everyday,
        [
            "Apollo Pharmacy", "MedPlus", "Netmeds", "PharmEasy", "Tata 1mg", "Apollo Hospitals", "Fortis Hospital",
            "Manipal Hospital", "Dr Lal PathLabs", "Thyrocare", "Practo", "Kauvery Hospital", "MIOT Hospital",
            "Sri Balaji Medicals", "Wellness Forever", "Aravind Eye Hospital", "Vasan Eye Care", "Clove Dental",
            "Sabka Dentist", "Metropolis Healthcare", "Narayana Health", "Star Health Insurance", "Frank Ross Pharmacy",
            "Guardian Pharmacy", "Dr Agarwals Eye Hospital", "SRL Diagnostics", "Truemeds", "Sri Ramachandra Medical Centre",
            "City Dental Clinic", "Vijaya Diagnostic Centre", "Lakshmi Medicals", "Aster Clinic",
        ]),
        ["Entertainment"] = new(99, 2500, Direction.Debit, Everyday,
        [
            "Netflix", "Spotify", "Amazon Prime Video", "JioHotstar", "BookMyShow", "PVR Inox", "Sony LIV", "Zee5",
            "YouTube Premium", "Steam Games", "PlayStation Store", "Apple Music", "Gaana", "JioSaavn", "Sun NXT",
            "Aha Video", "Wonderla", "Smaaash", "Timezone Games", "Google Play", "Xbox Game Pass", "Audible",
            "Kindle Unlimited", "Paytm Insider", "Fun City", "SPI Cinemas", "AGS Cinemas", "Dream11",
            "Crunchyroll", "Rohini Silver Screens", "Sathyam Cinemas", "Gaming Zone Arena",
        ]),
        ["EMI"] = new(1500, 60000, Direction.Debit, Mandates,
        [
            "HDFC Bank Home Loan EMI", "Bajaj Finance EMI", "SBI Car Loan", "ICICI Personal Loan", "Tata Capital",
            "Home Credit", "LIC Housing Finance", "Axis Bank Loan EMI", "IDFC First Bank Loan", "Kotak Mahindra Prime",
            "Muthoot Finance", "HDB Financial Services", "Aditya Birla Finance", "L and T Finance",
            "Cholamandalam Finance", "Sundaram Finance", "Mahindra Finance", "Shriram Finance", "PNB Housing",
            "SMFG India Credit", "KreditBee", "MoneyView Loans", "Navi Loans", "Fibe EarlySalary", "ZestMoney",
            "Hero FinCorp", "TVS Credit", "IndusInd Bank Loan", "Piramal Finance", "Poonawalla Fincorp",
            "Two Wheeler Loan Instalment", "Education Loan Repayment",
        ]),
        ["Investment"] = new(500, 50000, Direction.Debit, Mandates,
        [
            "Zerodha Broking", "Groww", "Upstox", "Kuvera", "Coin by Zerodha", "SBI Mutual Fund", "HDFC Mutual Fund",
            "ICICI Prudential MF", "Axis Mutual Fund", "Nippon India MF", "PPFAS Mutual Fund", "NPS Trust",
            "PPF Deposit", "Angel One", "5paisa", "ET Money", "Paytm Money", "INDmoney", "Smallcase",
            "Mirae Asset MF", "Kotak Mutual Fund", "UTI Mutual Fund", "BSE StAR MF ICCL", "NSE Clearing",
            "DSP Mutual Fund", "Motilal Oswal", "Sovereign Gold Bond", "Dhan", "CAMS SIP", "Quant Mutual Fund",
            "Indian Clearing Corp", "Recurring Deposit Instalment",
        ]),
        ["Salary"] = new(25000, 250000, Direction.Credit, [Template.SalaryCredit],
        [
            "Tata Consultancy Services", "Infosys Limited", "Wipro Limited", "HCL Technologies", "Cognizant Technology",
            "Tech Mahindra", "Accenture Solutions", "Capgemini India", "LTIMindtree", "Zoho Corporation", "Freshworks",
            "Mphasis", "IBM India", "Deloitte Consulting", "Amazon Development Centre", "Oracle India",
            "Hexaware Technologies", "Virtusa", "Persistent Systems", "Ramco Systems", "Sify Technologies",
            "Larsen and Toubro", "Ashok Leyland", "TVS Motor Company", "Sundaram Clayton", "Bosch India",
            "Siemens Healthineers", "Ford Business Solutions", "Standard Chartered GBS", "Bank of America Continuum",
        ]),
    };

    public static IReadOnlyList<string> Categories { get; } = [.. Specs.Keys];

    private static readonly string[] Handles = ["okaxis", "okhdfcbank", "ybl", "paytm", "oksbi", "okicici", "ibl", "axl", "apl"];
    private static readonly string[] Banks = ["HDFC BANK", "ICICI BANK", "STATE BANK OF INDIA", "AXIS BANK", "KOTAK BANK", "YES BANK", "IDFC FIRST"];
    private static readonly string[] Ifsc = ["HDFC", "ICIC", "SBIN", "UTIB", "KKBK", "YESB", "IDFB", "CITI", "HSBC"];
    private static readonly string[] Cities = ["CHENNAI", "BANGALORE", "MUMBAI", "HYDERABAD", "PUNE", "COIMBATORE", "GURGAON", "NEW DELHI"];
    private static readonly string[] UpiNotes = ["PAYMENT FROM PHONE", "UPI", "NA", "PAY", "COLLECT", ""];
    private static readonly string[] Months = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];

    /// <summary>
    /// Builds the four splits. Merchants are divided first, then rows, so "unseen merchants"
    /// really are absent from training; a plain random row split would leak every merchant
    /// into both sides and report a flattering score.
    /// </summary>
    public static Dataset Build(int seed, int rowsPerMerchant = 60)
    {
        var rng = new Random(seed);
        List<LabelledNarration> train = [], validation = [], seen = [], unseen = [];

        foreach (var (category, spec) in Specs)
        {
            var merchants = spec.Merchants.ToArray();
            rng.Shuffle(merchants);
            var unseenCount = Math.Max(1, merchants.Length / 5);
            var validationCount = Math.Max(1, merchants.Length * 15 / 100);

            for (var m = 0; m < merchants.Length; m++)
            {
                for (var i = 0; i < rowsPerMerchant; i++)
                {
                    var row = Make(rng, category, spec, merchants[m]);
                    if (m < unseenCount) unseen.Add(row);
                    else if (m < unseenCount + validationCount) validation.Add(row);
                    else if (i % 7 == 0) seen.Add(row);
                    else train.Add(row);
                }
            }
        }
        return new Dataset(train, validation, seen, unseen);
    }

    /// <summary>One narration for <paramref name="category"/>, using any of its merchants.</summary>
    public static LabelledNarration Sample(Random rng, string category, string? merchant = null, decimal? amount = null)
    {
        var spec = Specs[category];
        var row = Make(rng, category, spec, merchant ?? spec.Merchants[rng.Next(spec.Merchants.Length)]);
        return amount is null ? row : row with { Amount = amount.Value };
    }

    private static LabelledNarration Make(Random rng, string category, Spec spec, string merchant)
    {
        var template = spec.Templates[rng.Next(spec.Templates.Length)];
        // Log-uniform: many small amounts, few large ones, like real spending.
        var amount = (decimal)Math.Exp(Math.Log((double)spec.Min) + rng.NextDouble() * (Math.Log((double)spec.Max) - Math.Log((double)spec.Min)));
        return new LabelledNarration(Render(template, Noisy(merchant, rng), merchant, rng), Math.Round(amount, 2), spec.Direction, category, merchant);
    }

    private static string Render(Template template, string shown, string merchant, Random r) => template switch
    {
        Template.Upi => $"UPI/{Digits(r, 12)}/{shown}/{Vpa(merchant, r)}/{Pick(r, Banks)}",
        Template.UpiLong => $"UPI-{shown}-{Vpa(merchant, r)}-{Pick(r, Ifsc)}000{Digits(r, 4)}-{Digits(r, 12)}-{Pick(r, UpiNotes)}",
        Template.Pos => $"POS {Digits(r, 6)}XXXXXX{Digits(r, 4)} {shown} {Pick(r, Cities)}",
        Template.Neft => $"NEFT DR-{Pick(r, Ifsc)}000{Digits(r, 4)}-{shown}-NETBANK-{Digits(r, 10)}",
        Template.Imps => $"IMPS/{Digits(r, 12)}/{shown}/{Pick(r, Banks)}",
        Template.AchDebit => $"ACH D- {shown}-{Digits(r, 10)}",
        Template.Nach => $"NACH/DR/{shown}/{Digits(r, 8)}",
        Template.BillPay => $"BIL/ONL/{Digits(r, 9)}/{shown}/{Digits(r, 6)}",
        Template.NetBanking => $"INB/{Digits(r, 9)}/{shown}",
        Template.SalaryCredit => r.Next(3) switch
        {
            0 => $"NEFT CR-{Pick(r, Ifsc)}000{Digits(r, 4)}-{shown}-SALARY {Pick(r, Months)}",
            1 => $"SAL CR {shown} {Digits(r, 6)}",
            // Many employers pay with no "salary" keyword at all; only the name and the credit give it away.
            _ => $"NEFT CR-{Pick(r, Ifsc)}000{Digits(r, 4)}-{shown}-{Digits(r, 10)}",
        },
        _ => shown,
    };

    /// <summary>What banks do to merchant names: upper-case them, cut them short, squeeze out spaces.</summary>
    private static string Noisy(string merchant, Random r)
    {
        var text = r.Next(10) switch { < 7 => merchant.ToUpperInvariant(), < 9 => merchant, _ => merchant.ToLowerInvariant() };
        if (r.Next(4) == 0 && text.Length > 18) text = text[..r.Next(14, Math.Min(text.Length, 23))].TrimEnd();
        if (r.Next(10) == 0) text = text.Replace(" ", "");
        if (r.Next(30) == 0 && text.Length > 5) text = text.Remove(r.Next(1, text.Length - 1), 1);
        return text;
    }

    private static string Vpa(string merchant, Random r)
    {
        var letters = new string([.. merchant.Where(char.IsAsciiLetter).Take(r.Next(6, 14))]).ToLowerInvariant();
        return $"{letters}{(r.Next(3) == 0 ? Digits(r, 4) : "")}@{Pick(r, Handles)}";
    }

    private static string Pick(Random r, string[] items) => items[r.Next(items.Length)];

    private static string Digits(Random r, int count) =>
        string.Create(count, r, static (span, rng) => { for (var i = 0; i < span.Length; i++) span[i] = (char)('0' + rng.Next(10)); });
}

/// <param name="TrueCategories">The category each transaction was generated from, in the same order as <paramref name="Transactions"/>.</param>
public sealed record SampleStatement(IReadOnlyList<Transaction> Transactions, IReadOnlyList<string> TrueCategories, IReadOnlyList<Transaction> PlantedAnomalies);

/// <summary>
/// A believable six-month statement for the demo's "Use sample data" button: daily small spends
/// with a weekend bump, monthly salary, rent, EMI and SIP, and three planted oversized spends.
/// </summary>
public static class SampleStatementGenerator
{
    public static SampleStatement Generate(DateOnly lastDay, int days = 180, int seed = 7)
    {
        var rng = new Random(seed);
        var start = lastDay.AddDays(-(days - 1));
        var transactions = new List<(Transaction Txn, string Category)>();
        var planted = new List<Transaction>();

        Transaction Add(DateOnly date, string category, string? merchant = null, decimal? amount = null)
        {
            var row = SyntheticData.Sample(rng, category, merchant, amount);
            var txn = new Transaction(date, row.Narration, row.Amount, row.Direction);
            transactions.Add((txn, category));
            return txn;
        }

        decimal Between(int low, int high) => Math.Round((decimal)(low + rng.NextDouble() * (high - low)), 2);

        for (var date = start; date <= lastDay; date = date.AddDays(1))
        {
            var weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

            switch (date.Day)
            {
                case 1: Add(date, "Salary", "Zoho Corporation", 85000); break;
                case 3: Add(date, "Rent", "House Rent Ramesh Kumar", 18000); break;
                case 5: Add(date, "EMI", "Bajaj Finance EMI", 6450); break;
                case 7: Add(date, "Investment", "PPFAS Mutual Fund", 10000); break;
                case 9: Add(date, "Entertainment", "Netflix", 649); Add(date, "Entertainment", "Spotify", 119); break;
                case 12: Add(date, "Utilities", "TNEB TANGEDCO", Between(900, 2400)); break;
                case 14: Add(date, "Utilities", "ACT Fibernet", 1178); Add(date, "Utilities", "Airtel Postpaid", 499); break;
            }

            for (var i = rng.Next(weekend ? 3 : 2); i >= 0; i--) Add(date, "Food", amount: Between(110, weekend ? 900 : 480));
            if (rng.Next(10) < 6) Add(date, "Transport", amount: Between(60, 420));
            if (rng.Next(10) < (weekend ? 5 : 2)) Add(date, "Shopping", amount: Between(300, 2600));
            if (weekend && rng.Next(4) == 0) Add(date, "Entertainment", "PVR Inox", Between(380, 900));
            if (rng.Next(12) == 0) Add(date, "Health", amount: Between(180, 1400));
        }

        // Placed in the last third so each has plenty of ordinary history before it.
        planted.Add(Add(lastDay.AddDays(-52), "Shopping", "Croma", 48500));
        planted.Add(Add(lastDay.AddDays(-31), "Food", "Barbeque Nation", 9800));
        planted.Add(Add(lastDay.AddDays(-12), "Transport", "IndiGo Airlines", 14200));

        var ordered = transactions.OrderBy(t => t.Txn.Date).ToList();
        return new SampleStatement([.. ordered.Select(t => t.Txn)], [.. ordered.Select(t => t.Category)], planted);
    }
}
