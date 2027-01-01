using Axe.Windows.Automation;

// Controlla la finestra di un programma con le regole di Accessibility Insights: Accessibilita <processo> <schermata>
var scanner = ScannerFactory.CreateScanner(Config.Builder.ForProcessId(int.Parse(args[0])).Build());
var found = (await scanner.ScanAsync(null, default)).WindowScanOutputs.SelectMany(w => w.Errors)
    // Una finestra interna di Windows App SDK, dietro ai menu: LUMEN non la può cambiare e non si raggiunge da tastiera.
    .Where(e => e.Element.Properties.GetValueOrDefault("ClassName") != "InputSiteWindowClass").ToList();
Console.WriteLine($"ACCESSO {args[1]}: {found.Count} problemi");
foreach (var group in found.GroupBy(e => (Rule: e.Rule.ID, e.Element.Properties.GetValueOrDefault("ControlType"), Class: e.Element.Properties.GetValueOrDefault("ClassName"), Id: e.Element.Properties.GetValueOrDefault("AutomationId"), Name: e.Element.Properties.GetValueOrDefault("Name"))).Take(25))
    Console.WriteLine($"ACCESSO   {group.Count()} x {group.Key.Rule} su {group.Key.Item2} {group.Key.Class} id='{group.Key.Id}' nome='{group.Key.Name}': {group.First().Rule.Description}");
return found.Count;
