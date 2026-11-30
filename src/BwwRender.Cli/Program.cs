using BwwRender.Cli;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
return await CliApp.RunAsync(args, Console.Out, Console.Error);
