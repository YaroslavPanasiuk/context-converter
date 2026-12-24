using ContextConverter.Core.Shell;

// Writes the menu table for the C++ component, and fills in the manifest's class and file types.
// Usage: MenuTable <header to write> <manifest template> <manifest to write>
File.WriteAllText(args[0], StoreMenu.Header());
File.WriteAllText(args[2], File.ReadAllText(args[1])
    .Replace("{ClassId}", StoreMenu.ClassId)
    .Replace("{ItemTypes}", StoreMenu.ItemTypes().TrimStart()));
