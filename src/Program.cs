using LintCondition;
if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run(args.Length > 1 ? int.Parse(args[1]) : 18);
var game = new Game();
if (args.Length > 1 && args[0] == "--shots") game.Shots(args[1]); else game.Run();
return 0;
