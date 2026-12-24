using LintCondition;
if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run(args.Length > 1 ? int.Parse(args[1]) : 18);
// A headless guest for the self-test: joins a host from a separate process (as a friend's PC would), plays along for a few
// seconds, and reports whether its copy of the world kept in step.
if (args.Length > 4 && args[0] == "--netguest") return SelfTest.NetGuest(args[1], int.Parse(args[2]), args[3], args[4]);
// Hosting check: open a room on the real port, let the router forward it, and try joining back through the public address.
if (args.Length > 0 && args[0] == "--nettest") return SelfTest.NetCheck(args.Length > 1 ? int.Parse(args[1]) : SecureLink.Port);
var game = new Game();
if (args.Length > 1 && args[0] == "--shots") game.Shots(args[1]); else game.Run();
return 0;
