if(args.Length!=1)throw new ArgumentException("Supply an isolated extracted, independently SHA256-verified 1.2.1 release archive; never an active installation.");
Fixture.Run(args[0]);
