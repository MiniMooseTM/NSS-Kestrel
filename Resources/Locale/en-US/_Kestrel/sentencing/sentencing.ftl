kestrel-sentencing-title = Sentencing Console
kestrel-sentencing-id-slot = Suspect ID
kestrel-sentencing-unknown-name = Unknown

## Window
kestrel-sentencing-no-suspect = Insert the suspect's ID card.
kestrel-sentencing-suspect = Suspect: {$name} ({$job})
kestrel-sentencing-no-record-warning = [!] This ID has no station record. The report will print, but nothing is written to records.
kestrel-sentencing-eject = Eject ID
kestrel-sentencing-totals-header = Charges selected
kestrel-sentencing-totals-none = No charges selected.
kestrel-sentencing-totals = Brig: {$time}
    Fine: {$fine}
    {$felony}
kestrel-sentencing-totals-fine = {$min}-{$max} cr
kestrel-sentencing-totals-no-fine = not available for these charges
kestrel-sentencing-felony = Felony
kestrel-sentencing-misdemeanor = Misdemeanour
kestrel-sentencing-range-minutes = {$min}-{$max} min
kestrel-sentencing-range-to-hut = {$min} min - hold until transfer
kestrel-sentencing-range-with-fine = {$time}, or {$min}-{$max} cr
kestrel-sentencing-hut-short = hold until transfer
kestrel-sentencing-minutes = Brig time (minutes)
kestrel-sentencing-hut = Hold until transfer
kestrel-sentencing-fine = Fine (credits)
kestrel-sentencing-notes = Notes
kestrel-sentencing-notes-placeholder = What happened, evidence, witnesses
kestrel-sentencing-button-brig = Guilty: sentence to brig
kestrel-sentencing-button-fine = Guilty: fine only
kestrel-sentencing-help = Hover a charge to read it. Use the printed report on a brig timer to start the sentence.

kestrel-sentencing-severity-low = Low severity (misdemeanours)
kestrel-sentencing-severity-medium = Medium severity (felonies)
kestrel-sentencing-severity-high = High severity (felonies)

## Results
kestrel-sentencing-no-access = Access denied.
kestrel-sentencing-no-id = Insert the suspect's ID card first.
kestrel-sentencing-no-charges = Select at least one charge.
kestrel-sentencing-bad-minutes = That brig time is outside what these charges allow.
kestrel-sentencing-bad-fine = That fine is outside what these charges allow.
kestrel-sentencing-done = Sentence recorded. Printing incident report.
kestrel-sentencing-done-no-record = No station record found. Printing incident report only.

kestrel-sentencing-sentence-brig = {$minutes} minutes in the brig
kestrel-sentencing-sentence-hut = held until transfer
kestrel-sentencing-sentence-fine = fined {$fine} credits
kestrel-sentencing-history-line = {$charges}. Sentence: {$sentence}. Felony: {$felony}.

## Printed report
kestrel-sentencing-report-header = [head=2]Incident Report[/head]
kestrel-sentencing-report-prisoner = [bold]Prisoner:[/bold] {$name} ({$job})
kestrel-sentencing-report-officer = [bold]Sentencing officer:[/bold] {$name}
kestrel-sentencing-report-charges = [bold]Found guilty of:[/bold]
kestrel-sentencing-report-sentence = [bold]Sentence:[/bold] {$sentence}
kestrel-sentencing-report-felony = This conviction is a [bold]felony[/bold].
kestrel-sentencing-report-misdemeanor = This conviction is a misdemeanour.
kestrel-sentencing-report-notes = [bold]Notes:[/bold]

## Using the report on a brig timer
kestrel-sentencing-report-used = This report has already been used to start a timer.
kestrel-sentencing-report-hut = Held until transfer: there's no timer for this sentence.
kestrel-sentencing-report-no-time = This report has no brig time to set.
kestrel-sentencing-timer-busy = That timer is already running.
kestrel-sentencing-timer-set = Timer set: {$minutes} minutes for {$name}.

## Tabs
kestrel-sentencing-tab-sentence = Sentencing
kestrel-sentencing-tab-records = Records

## Records tab (convictions saved from earlier rounds)
kestrel-sentencing-records-none-tracked = No saved history for this ID. (Only crew who joined as one of their saved characters have one.)
kestrel-sentencing-records-loading = Loading records...
kestrel-sentencing-records-clean = {$name} has no prior convictions.
kestrel-sentencing-records-help = Convictions from earlier rounds. The Captain or Internal Affairs can expunge Low severity ones; anything more serious needs Central Command.
kestrel-sentencing-records-entry-header = Round {$round}, {$date}. {$severity}
kestrel-sentencing-records-entry-detail = Sentence: {$sentence}. {$felony}. Officer: {$officer}
kestrel-sentencing-records-admin-only = Can only be expunged by Central Command.
kestrel-sentencing-records-reason-placeholder = Reason for expunging
kestrel-sentencing-records-expunge = Expunge

kestrel-sentencing-expunge-no-access = Only the Captain or Internal Affairs can expunge records.
kestrel-sentencing-expunge-too-severe = Medium and High severity convictions can only be expunged by Central Command.
kestrel-sentencing-expunge-no-reason = Give a reason for expunging.
kestrel-sentencing-expunge-done = Conviction expunged.

## Fines and bank accounts
kestrel-sentencing-fine-ledger = Fine: {$charges}
kestrel-sentencing-report-fine-charged = The fine has been charged to the prisoner's account and paid to the station.
kestrel-sentencing-report-fine-not-charged = [bold]The fine could not be charged:[/bold] this person has no bank account. Collect it by hand.
