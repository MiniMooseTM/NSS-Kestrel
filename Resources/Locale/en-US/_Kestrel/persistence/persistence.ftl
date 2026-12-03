## How a saved conviction reads on the criminal record in later rounds
kestrel-persistence-prior-line = [Prior, round {$round}, {$date}] {$charges}. Sentence: {$sentence}. Felony: {$felony}.

## Admin commands
cmd-kestrelrecords-desc = Shows a player's saved characters and every saved conviction, expunged ones included.
cmd-kestrelrecords-help = Usage: kestrelrecords <username or user id>
cmd-kestrelrecords-arg-player = <username or user id>
cmd-kestrelrecords-no-player = No player found called {$player}.
cmd-kestrelrecords-no-characters = {$player} has no characters with Kestrel records yet (a character gets one the first time it spawns).
cmd-kestrelrecords-character = == {$name} (profile {$profile}): {$count} conviction(s)
cmd-kestrelrecords-conviction =   #{$id} round {$round}, {$date}: {$charges}. Sentence: {$sentence}. Officer: {$officer}
cmd-kestrelrecords-expunged =      EXPUNGED {$date} by {$by}: {$reason}

cmd-kestrelexpunge-desc = Expunges a saved conviction of any severity. It stays in the database, marked expunged.
cmd-kestrelexpunge-help = Usage: kestrelexpunge <conviction id> <reason>. Find the id with kestrelrecords.
cmd-kestrelexpunge-usage = Usage: kestrelexpunge <conviction id> <reason>
cmd-kestrelexpunge-failed = Conviction #{$id} doesn't exist or is already expunged.
cmd-kestrelexpunge-done = Conviction #{$id} expunged.
