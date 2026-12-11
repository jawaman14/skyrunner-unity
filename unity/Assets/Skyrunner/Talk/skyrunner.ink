// Skyrunner's talk (E4e). Each knot is a scene the game opens: `club` at the player's nightclub or hotel, `casino` at
// the Hotel Cielo on Isla Soberana, `lieutenant` with one of your lieutenants (the game names who), `rafa`
// with your uncle during the prologue's errands, `takeover`, which the game opens by itself the night he dies, `ending`, opened when an
// ending is reached (the game names which), `captives`, over one group of prisoners (the game names which), and `week`, Tino on the week's
// goals and the buyers' orders. The game sets the variables below before every line, and the scene acts only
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
VAR prologue = false
VAR prologue_step = 0
VAR me = ""
VAR men = 0
VAR ending_title = ""
VAR goals = ""
VAR goals_left = 0
VAR goals_count = 0
VAR order_count = 0
VAR order_text = ""
VAR war_text = ""
VAR cap_id = ""
VAR cap_text = ""
VAR cap_price = 0
VAR cap_from = ""
VAR cap_holder = ""
VAR cap_ours = false
VAR cap_men = 0
VAR cap_names = ""
VAR cap_payable = false
VAR tino_free = true
VAR order_more = ""
VAR who_held = ""
VAR houses = 0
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
+ [Book it.]
    ~ temp answer = act("night " + club_id + " " + kind)
    {ok():
        "{answer}." # speaker: Nando
        "I'll put the word round." # speaker: Nando
    - else:
        "Can't do it, boss. {answer}." # speaker: Nando
    }
    -> END
+ [Something else.]
    -> pick

// ------------------------------------------------------------------ the casino

=== casino ===
{at != casino_town:
    The Hotel Cielo is on Isla Soberana. You talk to the Family's people there, not from here.
    -> END
}
{not house_open:
    The doors of the Hotel Cielo are chained, and a man in a pressed uniform is reading a newspaper in front of them.
    -> END
}
Ochoa, the Family's man at the cage, looks up from the ledger.
{stake == 0: "A new face. The house is the Family's, but they sell tenths to people they like." | "Partner. You hold {stake} of the ten." } # speaker: Ochoa
-> menu

= menu
+ {stake < max_stake} [Buy a tenth of the house ({money(tenth_price)}).]
    ~ temp bought = act("stake 1")
    {ok():
        "{bought}. The Family sends its regards." # speaker: Ochoa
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
{who_held != "":
    {who_name} is held by {who_held}. Pay the ransom or wait; see the prisoners.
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
    - else:
        "You want the truth? Half of them would sell you for a week's wages. Me, I'm still here." # speaker: {who_name}
        A pause that goes on too long.
    }
    -> ask
+ {who_loyalty < 95} [Here, for you. A bonus of {money(bonus_cost)} from the safe.]
    ~ temp paid = act("bonus " + who_id)
    {ok():
        {who_name} counts it without looking like counting it.
        "I won't forget it, boss." # speaker: {who_name}
    - else:
        "Boss. {paid}." # speaker: {who_name}
    }
    -> ask
+ [What do you make a week?]
    "{money(who_wage * 7)}. Same as always." # speaker: {who_name}
    -> ask
+ [That's all.]
    {who_loyalty >= trouble_below:
        "Boss." # speaker: {who_name}
    - else:
        They nod, and don't move until you've gone.
    }
    -> END

=== function mood() ===
{
- who_loyalty >= 80: "Whatever you need, boss."
- who_loyalty >= 50: "Boss."
- who_loyalty >= trouble_below: "You wanted me?" They don't quite look at you.
- else: "Make it quick." Something has gone wrong between you.
}

// ------------------------------------------------------------------ Rafa, during the prologue (the errands of Game.Prologue)

=== rafa ===
{not prologue:
    Rafa's chair in the back room is empty. Somebody has left his glasses on the ledger, folded, the way he left them.
    -> END
}
{at != "club":
    Rafa is at the club. If you want a word, go home first.
    -> END
}
Rafa looks up from the ledger and takes his glasses off.
{prologue_step:
- 0: "The growers at Finca Morales have 200 lb for us. Up on the plain, past the reservoir. It goes to Warehouse 7 by the old port." # speaker: Rafa
- 1: "Good. Now sell a hundred pounds of it on the street in San Telmo Centro. Small, quick, and mind the patrols." # speaker: Rafa
- else: "Three thousand dollars, home, in this safe. Then we talk about real work." # speaker: Rafa
}
-> ask

= ask
+ {prologue_step == 0} [How do I pay the growers?]
    "Cash. You've got {money(cash)} on you. Not enough, you take it from the safe." # speaker: Rafa
    -> ask
+ {prologue_step == 0} [I'll take $500 from the safe.]
    ~ temp took = act("withdraw 500")
    {ok():
        He counts it out himself.
        "Bring back the receipt. Joking." # speaker: Rafa
    - else:
        "{took}." # speaker: Rafa
    }
    -> ask
+ {prologue_step == 1} [Where do I sell?]
    "Centro, the streets behind the market. Sell a little at a time; a full street pays less." # speaker: Rafa
    -> ask
+ {prologue_step == 2} [And the money from the street?]
    "Bring it here and put it in the safe. Dirty money stays in the safe until the club washes it." # speaker: Rafa
    -> ask
+ [What if somebody stops me on the road?]
    "Police, you pay or you run. Los Cuervos, you run. Don't be a hero for two hundred pounds of grass." # speaker: Rafa
    -> ask
+ [On my way.]
    "Go on, then. And {me}. Don't take the coast road." # speaker: Rafa
    -> END

// ------------------------------------------------------------------ the night Rafa dies (opened by the game at the takeover)

=== takeover ===
Tino Reyes is still in his driving gloves. There is glass in his hair.
"The coast road. They were waiting at the bend past the lighthouse. I got out the ditch side. He didn't." # speaker: Tino
"It's your chair now, boss." # speaker: Tino
-> ask

= ask
* [Who do we have left?]
    "{men} men who stayed, {houses} {houses == 1: house|houses} they didn't take, and the safe. They never touched the safe." # speaker: Tino
    -> ask
+ [Send word to Los Cuervos. A truce.]
    ~ temp answer = act("truce cuervos")
    {ok():
        "{answer}." # speaker: Tino
        He doesn't say what he thinks of it.
    - else:
        "They won't. {answer}." # speaker: Tino
    }
    -> ask
+ [We hit them back.]
    "Then we need men first. Recruit at the club, put Lalo on the road, and buy back what we lost one house at a time." # speaker: Tino
    -> ask
+ [Get some sleep, Tino. We start tomorrow.]
    "Tomorrow." # speaker: Tino
    He goes, and leaves the gloves on the bar.
    -> END

// ------------------------------------------------------------------ an ending (opened by the game; `ending_title` is its title)

=== ending ===
{ending_title:
- "The last crow":
    The last of Los Cuervos' houses burns until morning. Nobody calls the fire brigade.
    "That's the bend past the lighthouse paid for." # speaker: Tino
    Lalo pours two glasses and leaves one on the bar, in front of Rafa's chair.
- "Family business":
    The Morettis' trattoria changes its sign. The cook stays; the cook always stays.
    "They'll say we're the Family now." # speaker: Lalo
    "Let them. The Family paid its taxes." # speaker: Tino
- "Kingpin of Costa Brava":
    Six districts. Six envelopes on the desk every Sunday, and six men who stand up when you come in.
    "Rafa had two." # speaker: Tino
- "Clean hands":
    The bank manager calls you by your first name now, and sends a bottle at Christmas.
    "Half a million, and not a dirty dollar in it. Your uncle would have laughed." # speaker: Lalo
- "The fall":
    The club is dark. Somebody else's men are counting the float.
    Whatever is left of the name, somebody else carries it now.
- else:
    Something has ended. The island has not noticed.
}
The island goes on, and so can you.
+ [Carry on.]
    -> END

// ------------------------------------------------------------------ prisoners (E4b), one group, either side of the table

=== captives ===
{cap_id == "":
    There is nobody to bargain over.
    -> END
}
{cap_ours: -> theirs_holding}
{cap_payable:
    A boy on a moped brings word from {cap_from}. They want {cap_names} back, and they'll pay {money(cap_price)}.
- else:
    A boy on a moped brings word from {cap_from}. They want {cap_names} back, but {money(cap_price)} is more than they can spare just now.
}
-> we_hold

= we_hold
+ {cap_payable} [Take the money.]
    ~ temp sold = act("ransom " + cap_id)
    {ok():
        The money comes in a cake box. {sold}.
    - else:
        The boy shrugs.
        "{sold}." # speaker: The boy
    }
    -> END
+ {cap_men > 0} [Put the men on our payroll instead.]
    ~ temp hired = act("enlist " + cap_id)
    {ok(): {hired}. They don't look happy about it. | {hired}.}
    {ok() && cap_id != "": -> we_hold}
    -> END
+ [Let them go. Word gets around.]
    ~ temp freed = act("release " + cap_id)
    {freed}.
    -> END
+ [Not yet.]
    "I'll tell them." # speaker: The boy
    -> END

= theirs_holding
A note under the club door, in pencil: {cap_holder} have {cap_names} of yours. {money(cap_price)} and they walk.
+ [Pay it from the safe ({money(safe)}).]
    ~ temp paid = act("ransom " + cap_id)
    {ok():
        {paid}. {tino_free: Tino drives out with the money and comes back with a full car.|You drive out with the money yourself and come back with a full car.}
    - else:
        Not today: {paid}.
    }
    -> END
+ [Not yet.]
    {tino_free: Tino folds the note and puts it in the ledger.|You fold the note and put it in the ledger.}
    -> END

// ------------------------------------------------------------------ the week (Tino keeps the book of what the island wants)

=== week ===
{prologue:
    Tino is polishing Rafa's car.
    "Ask your uncle, kid. He gives the orders." # speaker: Tino
    -> END
}
Tino has the week written on the back of a beer mat.
{goals_count == 0:
    "Nothing written down this week, boss." # speaker: Tino
- else:
    {goals_left == 0: "Everything on the list is done. Rafa never managed that." | "{goals_left} of {goals_count} still to do." } # speaker: Tino
}
-> ask

= ask
+ {goals_count > 0} [Read me the list.]
    {goals}
    -> ask
+ [Anyone buying?]
    {order_count == 0:
        "Nobody's asking. Sell on the street, or wait for a hotel to run dry." # speaker: Tino
    - else:
        "{order_text}{order_more}" # speaker: Tino
        "Whoever gets the first load there has it. The rest of the island can watch." # speaker: Tino
    }
    -> ask
+ {war_text != ""} [What's going on with the prices?]
    "{war_text}" # speaker: Tino
    -> ask
+ [That's all.]
    "Boss." # speaker: Tino
    -> END
