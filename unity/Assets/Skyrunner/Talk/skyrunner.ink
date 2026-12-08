// Skyrunner's talk (E4e). Each knot is a scene the game opens: `club` at the player's nightclub or hotel, `casino` at
// the Hotel Cielo on Isla Soberana, `lieutenant` with one of your lieutenants (the game names who). The game sets the variables below before every line, and the scene acts only
// through act(cmd), a console command whose answer comes back as text; ok() says whether it was done. So a scene can
// never do what the console can't, and every refusal the player hears is the sim's own reason. money(n) writes $1,500.
// Content is fictional (AGENTS.md). Lines tagged "speaker:" are said by that person.

EXTERNAL act(cmd)
EXTERNAL ok()
EXTERNAL money(n)

VAR bank = 0
VAR safe = 0
VAR cash = 0
VAR at = ""
VAR renown_name = ""
VAR club_name = ""
VAR club_id = ""
VAR night_ready = false
VAR night_booked = ""
VAR night_wait = ""
VAR cost_band = 0
VAR cost_headliner = 0
VAR cost_private = 0
VAR stake = 0
VAR max_stake = 4
VAR tenth_price = 0
VAR house_open = true
VAR casino_town = ""
VAR caged_today = 0
VAR cage_cap = 0
VAR casino_till = 0
VAR who_id = ""
VAR who_name = ""
VAR who_loyalty = 0
VAR who_out = false
VAR who_party = ""
VAR who_wage = 0
VAR bonus_cost = 0
VAR trouble_below = 35

-> END

// ------------------------------------------------------------------ the club

=== club ===
{club_name == "":
    Nobody here works for you. A club of your own comes first.
    -> END
}
Nando is counting last night's float behind the bar at {club_name}.
"Boss. The bank has {money(bank)}. You want something on this week?" # speaker: Nando
{night_booked != "":
    "We've got {night_booked} booked already. Doors at eight." # speaker: Nando
    -> END
}
{not night_ready:
    "We had a night already. The next one in {night_wait}. Folk need to miss us." # speaker: Nando
    -> END
}
-> pick

= pick
+ [A band. {money(cost_band)}.]
    -> book("band", "A band. Cheap, loud, and the bar does a second day's money.")
+ [A headliner. {money(cost_headliner)}.]
    -> book("headliner", "A name from the mainland. The whole town comes, and half of it wants something for the nose after.")
+ [A private night. {money(cost_private)}.]
    -> book("private", "The back room, the right people, no photographers. The Family likes that, and the law forgets.")
+ [Not this week.]
    "Your money." # speaker: Nando
    -> END

= book(kind, pitch)
"{pitch}" # speaker: Nando
* [Book it.]
    ~ temp answer = act("night " + club_id + " " + kind)
    {ok():
        "{answer}." # speaker: Nando
        "I'll put the word round." # speaker: Nando
    - else:
        "Can't do it, boss. {answer}." # speaker: Nando
    }
    -> END
* [Something else.]
    -> pick

// ------------------------------------------------------------------ the casino

=== casino ===
{at != casino_town:
    The Hotel Cielo is on Isla Soberana. You talk to the General's people there, not from here.
    -> END
}
{not house_open:
    The doors of the Hotel Cielo are chained, and a man in a pressed uniform is reading a newspaper in front of them.
    -> END
}
Ochoa, the General's man at the cage, looks up from the ledger. # speaker: Ochoa
{stake == 0: "A new face. The house is the General's, but he sells tenths to people he likes." | "Partner. You hold {stake} of the ten." } # speaker: Ochoa
-> menu

= menu
+ {stake < max_stake} [Buy a tenth of the house ({money(tenth_price)}).]
    ~ temp bought = act("stake 1")
    {ok():
        "{bought}. The General sends his regards." # speaker: Ochoa
    - else:
        "Not today. {bought}." # speaker: Ochoa
    }
    -> menu
+ {stake > 0 && casino_till > 0} [Collect your share ({money(casino_till)}).]
    ~ temp paid = act("casino collect")
    "{paid}." # speaker: Ochoa
    -> menu
+ {caged_today < cage_cap && cash > 0} [Pass dirty money through the cage (you carry {money(cash)}).]
    "The cage takes up to {money(cage_cap)} a day: eight for the Family, ten for the General, the rest comes back as winnings." # speaker: Ochoa
    ++ [All of it.]
        ~ temp caged = act("cage all")
        {ok(): "{caged}." | "No. {caged}."} # speaker: Ochoa
    ++ [Two thousand.]
        ~ temp answer2 = act("cage 2000")
        {ok(): "{answer2}." | "No. {answer2}."} # speaker: Ochoa
    ++ [Not today.]
    -- -> menu
+ [Leave.]
    "Good luck at the tables." # speaker: Ochoa
    -> END

// ------------------------------------------------------------------ a lieutenant (E4c's loyalty, in person)

=== lieutenant ===
{who_name == "":
    Nobody by that name answers to you.
    -> END
}
{who_out:
    {who_name} is laid up and not taking visitors. Ask again when they are back on their feet.
    -> END
}
{who_party != "": You find {who_name} with {who_party}. | You find {who_name} at the club, waiting for work.}
{mood()} # speaker: {who_name}
-> ask

= ask
+ [How are the men?]
    {
    - who_loyalty >= 80: "Paid on time, fed, nobody's talking to the Cuervos. They'd walk into the sea for you." # speaker: {who_name}
    - who_loyalty >= 50: "They grumble. Men grumble. Nobody's going anywhere." # speaker: {who_name}
    - who_loyalty >= trouble_below: "Some of them are counting what they're owed. I'd keep the paydays coming." # speaker: {who_name}
    - else: "You want the truth? Half of them would sell you for a week's wages. Me, I'm still here." A pause that goes on too long. # speaker: {who_name}
    }
    -> ask
+ {who_loyalty < 95} [Here, for you. A bonus of {money(bonus_cost)} from the safe.]
    ~ temp paid = act("bonus " + who_id)
    {ok():
        {who_name} counts it without looking like counting it. "I won't forget it, boss." # speaker: {who_name}
    - else:
        "Boss. {paid}." # speaker: {who_name}
    }
    -> ask
+ [What do you make a week?]
    "{money(who_wage * 7)}. Same as always." # speaker: {who_name}
    -> ask
+ [That's all.]
    {who_loyalty >= trouble_below: "Boss." | They nod, and don't move until you've gone.} # speaker: {who_name}
    -> END

=== function mood() ===
{
- who_loyalty >= 80: "Whatever you need, boss."
- who_loyalty >= 50: "Boss."
- who_loyalty >= trouble_below: "You wanted me?" They don't quite look at you.
- else: "Make it quick." Something has gone wrong between you.
}
