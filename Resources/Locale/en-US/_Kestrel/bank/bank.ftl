## ATM window
kestrel-atm-title = NanoTrasen Employee Banking
kestrel-atm-card-label = Card:{" "}
kestrel-atm-insert-card = Insert an ID card
kestrel-atm-eject = Eject
kestrel-atm-balance-label = Balance:{" "}
kestrel-atm-credits = {$amount} cr
kestrel-atm-no-account-short = No account
kestrel-atm-locked-short = Enter PIN
kestrel-atm-pin-placeholder = 4-digit PIN
kestrel-atm-pin-enter = Enter
kestrel-atm-amount-placeholder = Amount
kestrel-atm-withdraw = Withdraw
kestrel-atm-deposit-label = Cash slot:{" "}
kestrel-atm-deposit = Deposit
kestrel-atm-cash-empty = Empty
kestrel-atm-cash-invalid = Not credits
kestrel-atm-pin-hint-new = Protect this account with a PIN:
kestrel-atm-pin-hint-change = Change the PIN, or leave it empty to remove it:
kestrel-atm-newpin-placeholder = New 4-digit PIN
kestrel-atm-pin-set-button = Set PIN
kestrel-atm-pin-remove-button = Remove PIN

## ATM entity
kestrel-atm-id-slot = ID card
kestrel-atm-cash-slot = Cash
kestrel-atm-unknown-name = Unknown

## ATM results
kestrel-atm-no-card = Insert an ID card first.
kestrel-atm-no-account = This card has no account.
kestrel-atm-locked = Enter the PIN first.
kestrel-atm-bad-amount = Invalid amount.
kestrel-atm-insufficient-funds = Insufficient funds.
kestrel-atm-withdraw-done = Withdrawal approved.
kestrel-atm-no-cash = Put cash in the slot first.
kestrel-atm-wrong-cash = The ATM only accepts credits.
kestrel-atm-deposit-done = Deposit accepted.
kestrel-atm-pin-accepted = PIN accepted.
kestrel-atm-pin-wrong = Incorrect PIN.
kestrel-atm-pin-too-many = Too many incorrect PINs. Card ejected.
kestrel-atm-pin-invalid = A PIN is exactly 4 digits.
kestrel-atm-pin-set = PIN set.
kestrel-atm-pin-cleared = PIN removed.

## Transaction descriptions (shown to admins in kestrelbank)
kestrel-atm-ledger-withdraw = Cash withdrawal at {$atm}
kestrel-atm-ledger-deposit = Cash deposit at {$atm}

## Round end
kestrel-bank-salary-paid = Payday: {$amount} credits have been paid into your account for this week. New balance: {$balance} credits.

## Admin commands (descriptions: cmd-<command>-desc / -help)
cmd-bank-desc = Shows a player's characters' saved bank balances, PIN, suspension and recent transactions.
cmd-bank-help = Usage: bank <username or user id>
cmd-bank-no-account = == {$name} (profile {$profile}): no bank account
cmd-bank-character = == {$name} (profile {$profile}): {$balance} cr, PIN: {$pin}, suspended: {$suspended}
cmd-bank-transaction =   {$date} round {$round}: {$amount} ({$kind}) {$details}

cmd-bankadjust-desc = Adds money to (or, with a negative amount, removes it from) a character's bank account. Saved immediately.
cmd-bankadjust-help = Usage: bankadjust <profile id> <amount> <reason>. Find the profile id with bank.
cmd-bankadjust-usage = Usage: bankadjust <profile id> <amount> <reason>
cmd-bankadjust-no-account = Profile {$profile} has no bank account.
cmd-bankadjust-done = Done. Profile {$profile} now has {$balance} cr.

cmd-banksuspend-desc = Suspends or reinstates a character's bank account. Saved immediately.
cmd-banksuspend-help = Usage: banksuspend <profile id> <on|off> <reason>
cmd-banksuspend-usage = Usage: banksuspend <profile id> <on|off> <reason>
cmd-banksuspend-on = Profile {$profile}'s account is suspended.
cmd-banksuspend-off = Profile {$profile}'s account is reinstated.

cmd-ccbalance-desc = Shows the Central Command account's balance and recent transactions.
cmd-ccbalance-help = Usage: ccbalance
cmd-ccbalance-result = Central Command account: {$saved} cr saved, {$live} cr now (this round's changes save at round end).

cmd-ccadjust-desc = Adds money to (or, with a negative amount, removes it from) the Central Command account. Saved immediately.
cmd-ccadjust-help = Usage: ccadjust <amount> <reason>
cmd-ccadjust-usage = Usage: ccadjust <amount> <reason>

cmd-bankstatus-desc = Shows this round's bank accounts live: balance, unsaved changes, time on shift, suspension and this week's salary.
cmd-bankstatus-help = Usage: bankstatus
cmd-bankstatus-none = No bank accounts are loaded this round.
cmd-bankstatus-temporary = temporary
cmd-bankstatus-header = Pay week {$week}. A shift qualifies after {$minutes} minutes on shift.
cmd-bankstatus-row = #{$number} {$name} (profile {$profile}, {$job}): {$balance} cr now ({$pending} unsaved, {$count} change(s)). On shift {$shift} min, qualifies: {$qualifies}. Week salary {$salary}, already paid {$paid}. Suspended: {$suspended}. Antagonist: {$antag}

cmd-payreset-desc = Forgets that this week's salary was paid, so the next qualifying shift pays it again. For testing.
cmd-payreset-help = Usage: payreset <profile id | all>. Find the profile id with bank or bankstatus.
cmd-payreset-usage = Usage: payreset <profile id | all>
cmd-payreset-done = Reset {$count} salary record(s) for the week of {$week}.

## Central Command account
kestrel-bank-central-name = Central Command

## ATM: suspended accounts
kestrel-atm-suspended = This account is suspended. Contact the Head of Personnel.
kestrel-atm-suspended-balance = {$amount} cr (SUSPENDED)

## Bank administration console
kestrel-bank-console-title = Bank Administration
kestrel-bank-console-id-slot = ID card
kestrel-bank-console-card = Card: {$name}
kestrel-bank-console-account-saved = Account #{$number}
kestrel-bank-console-account-temporary = Account #{$number} (temporary: closes at the end of the shift)
kestrel-bank-console-account-none = This card has no bank account.
kestrel-bank-console-open-button = Open temporary account
kestrel-bank-console-balance = Balance: {$amount} cr
kestrel-bank-console-suspended-status = SUSPENDED: {$reason}
kestrel-bank-console-funds-header = Amount, and where it comes from or goes to
kestrel-bank-console-reason-placeholder = Reason (required)
kestrel-bank-console-add = Add funds
kestrel-bank-console-remove = Remove funds
kestrel-bank-console-suspend-button = Suspend account
kestrel-bank-console-reinstate-button = Lift suspension
kestrel-bank-console-help = Add funds takes the money from the chosen source. Remove funds sends it there, even if that puts this account in debt. Central Command transfers need the Captain.
kestrel-bank-console-history-header = Recent transactions
kestrel-bank-console-history-empty = No transactions yet.
kestrel-bank-console-history-entry = {$date}  {$amount} cr  {$kind}: {$details}
kestrel-bank-console-history-unsaved = (this shift)
kestrel-bank-console-cp-department = Department: {$name} ({$balance} cr)
kestrel-bank-console-cp-central = Central Command ({$balance} cr), Captain only
kestrel-bank-console-cp-crew = Crew: #{$number} {$name}

kestrel-bank-console-no-access = Access denied.
kestrel-bank-console-no-card = Insert an ID card first.
kestrel-bank-console-no-account = This card has no bank account.
kestrel-bank-console-has-account = This card already has an account.
kestrel-bank-console-opened = Temporary account #{$number} opened.
kestrel-bank-console-no-reason = Give a reason.
kestrel-bank-console-bad-counterparty = That source or destination isn't available.
kestrel-bank-console-source-short = The source doesn't have enough funds.
kestrel-bank-console-central-captain = Only the Captain can move Central Command funds.
kestrel-bank-console-added = Added {$amount} cr from {$other}.
kestrel-bank-console-removed = Removed {$amount} cr, sent to {$other}.
kestrel-bank-console-already-suspended = This account is already suspended.
kestrel-bank-console-not-suspended = This account isn't suspended.
kestrel-bank-console-suspended = Account suspended.
kestrel-bank-console-reinstated = Suspension lifted.
kestrel-bank-console-ledger-in = Transfer from {$other}: {$reason} (by {$by})
kestrel-bank-console-ledger-out = Transfer to {$other}: {$reason} (by {$by})
