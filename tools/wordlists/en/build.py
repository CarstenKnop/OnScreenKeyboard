#!/usr/bin/env python3
"""Build the English starter word lists (US and UK) for word prediction.

Input: the fragment files next to this script, named ``<band>-<nn>-<theme>.txt``
(for example ``0-00-top.txt`` or ``2-21-nouns-food-health.txt``). A fragment
holds one entry per line; blank lines and lines starting with ``#`` are
ignored. The fragments are written in US spelling.

Bands: 0 = the hand-ordered top of the list, 1 = the core vocabulary by theme,
2 = everyday words by theme, 3 = less frequent words.

Order of the US list:
  * The bands are concatenated in ascending order (band 0 = most frequent).
  * Inside a band the fragments are interleaved proportionally: every fragment
    keeps its own order and is spread evenly over the whole band, so that for
    example the first names of band 2 do not all rank above or below the nouns
    of band 2. A band with a single fragment is copied as it is.
  * Duplicates are removed, keeping the first occurrence. The comparison
    ignores letter case, so a list never holds two entries that differ only in
    case ("May" / "may"). Such an entry keeps the rank of its first occurrence
    and is written in lower case when a lower-case variant exists, because a
    keyboard can capitalise a lower-case entry but not the reverse.

Rejected (reported and left out): entries containing a space, a digit or any
character other than a-z, A-Z, apostrophe and hyphen, and entries that do not
start and end with a letter.

The UK list is derived from the US list with the tables in this script:
spelling pairs (``UK_SPELLINGS``), British everyday words inserted or promoted
(``UK_WORDS``) and American-only words moved to the end (``US_ONLY``). A word
never appears in both its US and its UK spelling in the same file.

Output:

    src/OnScreenKeyboard.App/Dictionaries/en-US.txt
    src/OnScreenKeyboard.App/Dictionaries/en-GB.txt

UTF-8 without BOM, LF line ends. The first line is a ``#`` comment. Every other
line is ``word<TAB>count``, most frequent first. The count is a pseudo-frequency
derived from the rank only (rank 1 is the first word):

    count = round(20000000 / (rank + 2.7))

Usage:
    python tools/wordlists/en/build.py            write both lists
    python tools/wordlists/en/build.py --check    verify the lists are current
    python tools/wordlists/en/build.py --verbose  per-fragment numbers, unused pairs
"""

from __future__ import annotations

import argparse
import re
import sys
from dataclasses import dataclass, field
from fractions import Fraction
from itertools import groupby
from pathlib import Path

# absolute(), not resolve(): on a mapped network drive resolve() turns the drive letter into a UNC path.
HERE = Path(__file__).absolute().parent
REPO_ROOT = HERE.parents[2]
DEFAULT_OUT_DIR = REPO_ROOT / "src" / "OnScreenKeyboard.App" / "Dictionaries"

FRAGMENT_NAME = re.compile(r"(?P<band>[0-9])-(?P<seq>[0-9]{2})-[a-z0-9-]+\.txt")
ENTRY_PATTERN = re.compile(r"[A-Za-z](?:[A-Za-z'-]*[A-Za-z])?")

MIN_ENTRIES = 8000
MIN_SPELLING_PAIRS = 150

HEADER = (
    "# English ({region}) starter word list (demo quality, generated). "
    "Replace with a corpus-based list for release."
)

# ---------------------------------------------------------------------------
# UK mapping tables
# ---------------------------------------------------------------------------

# US spelling -> UK spelling. Every left-hand word is replaced in the UK list;
# the build fails if a right-hand word occurs in the US list or a left-hand
# word survives in the UK list. Words where British English keeps the American
# spelling for another sense (program, meter, practice, license, check, curb)
# are deliberately NOT here: the British word is added through UK_WORDS and
# the shared spelling stays.
_SPELLING_PAIRS = """
# -or / -our
color colour
colors colours
colored coloured
coloring colouring
colorful colourful
favor favour
favors favours
favored favoured
favorite favourite
favorites favourites
favorable favourable
honor honour
honors honours
honored honoured
honoring honouring
honorable honourable
labor labour
neighbor neighbour
neighbors neighbours
neighborhood neighbourhood
neighborhoods neighbourhoods
neighboring neighbouring
behavior behaviour
behaviors behaviours
behavioral behavioural
flavor flavour
flavors flavours
flavored flavoured
flavoring flavouring
humor humour
rumor rumour
rumors rumours
harbor harbour
harbors harbours
armor armour
odor odour
odors odours
vapor vapour
endeavor endeavour
vigor vigour
rigor rigour
parlor parlour
tumor tumour
tumors tumours
savor savour
savory savoury
splendor splendour
demeanor demeanour

# -er / -re
center centre
centers centres
centered centred
theater theatre
theaters theatres
fiber fibre
fibers fibres
liter litre
liters litres
kilometer kilometre
kilometers kilometres
centimeter centimetre
centimeters centimetres
millimeter millimetre
millimeters millimetres
caliber calibre
somber sombre
meager meagre

# -ize / -ise and -yze / -yse
organize organise
organizes organises
organized organised
organizing organising
organizer organiser
organizers organisers
organization organisation
organizations organisations
organizational organisational
disorganized disorganised
reorganize reorganise
reorganized reorganised
realize realise
realizes realises
realized realised
realizing realising
realization realisation
recognize recognise
recognizes recognises
recognized recognised
recognizing recognising
recognizable recognisable
unrecognized unrecognised
apologize apologise
apologizes apologises
apologized apologised
apologizing apologising
analyze analyse
analyzes analyses
analyzed analysed
analyzing analysing
paralyze paralyse
paralyzed paralysed
criticize criticise
criticizes criticises
criticized criticised
criticizing criticising
emphasize emphasise
emphasizes emphasises
emphasized emphasised
emphasizing emphasising
specialize specialise
specializes specialises
specialized specialised
specializing specialising
summarize summarise
summarizes summarises
summarized summarised
summarizing summarising
memorize memorise
memorized memorised
memorizing memorising
minimize minimise
minimized minimised
minimizing minimising
maximize maximise
maximized maximised
maximizing maximising
optimize optimise
optimized optimised
optimizing optimising
optimization optimisation
prioritize prioritise
prioritized prioritised
prioritizing prioritising
authorize authorise
authorized authorised
unauthorized unauthorised
authorization authorisation
customize customise
customized customised
customizing customising
finalize finalise
finalized finalised
finalizing finalising
utilize utilise
utilized utilised
utilizing utilising
visualize visualise
visualizing visualising
categorize categorise
categorized categorised
characterize characterise
civilized civilised
civilization civilisation
normalize normalise
standardize standardise
standardized standardised
stabilize stabilise
sympathize sympathise
synchronize synchronise
synchronized synchronised
generalize generalise
personalize personalise
personalized personalised
publicize publicise
socialize socialise
socializing socialising
capitalize capitalise
digitize digitise
fertilizer fertiliser
jeopardize jeopardise
hospitalized hospitalised
penalize penalise
scrutinize scrutinise
initialize initialise
agonizing agonising
appetizer appetiser
appetizers appetisers
legalize legalise
modernize modernise
monetize monetise
mobilize mobilise
neutralize neutralise
revolutionize revolutionise
subsidize subsidise
symbolize symbolise
familiarize familiarise
harmonize harmonise
materialize materialise
rationalize rationalise
revitalize revitalise
patronizing patronising
mesmerizing mesmerising
moisturize moisturise
moisturizer moisturiser
sanitize sanitise
sanitizer sanitiser
sterilize sterilise
energize energise
hypnotize hypnotise
immunize immunise
incentivize incentivise
privatize privatise
randomize randomise
cozy cosy

# -ense / -ence
defense defence
defenses defences
offense offence
offenses offences
pretense pretence

# -og / -ogue
catalog catalogue
catalogs catalogues
analog analogue

# single l / double l
traveling travelling
traveled travelled
traveler traveller
travelers travellers
canceled cancelled
canceling cancelling
modeling modelling
modeled modelled
labeled labelled
labeling labelling
leveled levelled
leveling levelling
fueled fuelled
fueling fuelling
signaled signalled
signaling signalling
counselor counsellor
counselors counsellors
counseling counselling
jewelry jewellery
jeweler jeweller
marvelous marvellous
totaled totalled
dialed dialled
dialing dialling
quarreled quarrelled
quarreling quarrelling
snorkeling snorkelling
shoveling shovelling
channeled channelled
equaled equalled
paneling panelling
woolen woollen
chili chilli
fulfill fulfil
fulfills fulfils
fulfillment fulfilment
enroll enrol
enrolls enrols
enrollment enrolment
skillful skilful
willful wilful
installment instalment
installments instalments
instill instil
appall appal
distill distil
enthrall enthral

# other spelling differences
gray grey
aluminum aluminium
airplane aeroplane
airplanes aeroplanes
mustache moustache
pajamas pyjamas
plow plough
skeptical sceptical
skeptic sceptic
skepticism scepticism
tire tyre
tires tyres
math maths
aging ageing
judgment judgement
judgments judgements
acknowledgment acknowledgement
artifact artefact
artifacts artefacts
anesthesia anaesthesia
anesthetic anaesthetic
diarrhea diarrhoea
pediatric paediatric
pediatrician paediatrician
orthopedic orthopaedic
leukemia leukaemia
anemia anaemia
gynecologist gynaecologist
maneuver manoeuvre
maneuvers manoeuvres
sulfur sulphur
licorice liquorice
mold mould
molds moulds
moldy mouldy
omelet omelette
omelets omelettes
donut doughnut
donuts doughnuts
practicing practising
practiced practised
specialty speciality
specialties specialities
drive-thru drive-through

# compounds written closed in American and hyphenated in British usage
checkup check-up
coworker co-worker
coworkers co-workers
startup start-up
startups start-ups
makeup make-up
breakup break-up
nonprofit non-profit
nighttime night-time
"""

# British everyday words: "word position". The position is either a rank in
# the UK list (1 = most frequent) or "after:<word>", which places the entry
# directly behind that word of the US list. A word that is already in the list
# is promoted to the given position (it is never moved down).
_UK_WORDS = """
# family and people
mum after:mom
mums after:moms
mum's after:mom's
mummy after:mommy
mate 600
mates 1200
lad 2000
lads 2200
lass 4000
bloke 2500
blokes 4000
chap 3000
flatmate after:roommate
flatmates after:roommates
housemate 3200
housemates 3400
grandad after:grandpa
nan 3500
gran 3500

# spellings that exist next to the shared one
programme after:program
programmes after:programs
metre after:meter
metres after:meters
practise after:practice
licence after:license
cheque 2500
cheques 4000
kerb 4500
draught 4500
tonne 3500
tonnes 3600
enquiry after:inquiry
enquiries 3000
learnt after:learned
spelt after:spelled
dreamt after:dreamed
burnt after:burned
smelt after:smelled
spilt after:spilled
leapt after:leaped
whilst 1500
amongst 2500

# everyday vocabulary
cheers 400
lovely 500
brilliant 700
proper 900
fancy 900
reckon 1200
sorted 1500
shall 700
ought 2000
alright 500
hiya 1500
cheerio 4500
aye 3500
wee 3000
bloody 1500
blimey 4500
posh 3000
daft 3500
dodgy 3000
cheeky 2500
knackered 3500
gutted 3500
chuffed 4000
rubbish 1000
bin 1200
bins 2500
loo 2000
queue 1200
queues 3000
queued 3200
queuing 3000
fortnight 1800
fortnightly 4500
holiday 500
holidays 900
autumn 1500
diary 1500
rota 3000
post 500
parcel 1200
parcels 2500
postcode 1800
postman 3500
postbox 4500
letterbox 4500
quid 2000
pound 900
pounds 800
pence 2500
penny 2500
pennies 4000
tenner 3500
fiver 3500
cashpoint 4000

# home, clothes and food
flat 700
flats 1500
garden 600
gardens 2000
bungalow 4500
cupboard 2200
cupboards 3000
wardrobe 2000
cooker after:stove
hob 4500
duvet 3500
settee 4500
torch after:flashlight
plaster 3500
plasters 4000
tin 2500
tins 3500
telly 2500
trousers after:pants
jumper after:sweater
trainers after:sneakers
wellies 4500
brolly 4500
nappy after:diaper
nappies after:diapers
pram 4000
pushchair after:stroller
dummy after:pacifier
cot after:crib
ladybird after:ladybug
hoover 4500
biro 4800
advert 2500
adverts 3500
trolley 3500
biscuit 2500
biscuits 2800
crisps 2200
sweets after:candy
takeaway after:takeout
pudding 2000
porridge after:oatmeal
courgette after:zucchini
aubergine after:eggplant
coriander after:cilantro
starter 2500
starters 3000
mince 3500
prawns after:shrimp
prawn 4500
custard 4000
whisky after:whiskey
scone 3500
scones 3600
crumpets 4200
cuppa 2500
pub 800
pubs 2500
pint 1200
pints 2000
lager 3000
cider 3000
squash 3500
fizzy 4000
lolly 4500
chemist 2500

# transport and travel
lorry after:truck
lorries after:trucks
motorbike after:motorcycle
sledge after:sled
motorway after:highway
pavement after:sidewalk
roundabout 2800
petrol 1500
windscreen 4000
bonnet 4200
boot 2500
caravan 3500
van 1500
tube 2000
railway 1800
timetable 2200
MOT 3000
Heathrow 2500
Gatwick 3000
Stansted 4000

# work, school and public life
uni 1200
term 900
revision 2500
revise 3000
revising 3500
headteacher 3500
headmaster 4500
freshers 4500
payslip 4500
lecturer 3500
half-term 2500
GCSE 3000
GCSEs 3200
A-level 3500
A-levels 3500
CV after:resume
redundant 3500
redundancy 3500
solicitor after:attorney
solicitors 3500
barrister 4500
council 1000
NHS 1000
GP 1500
BBC 1500
VAT 2500
MP 2500
MPs 3000

# sport
football 600
footballer 3000
cricket 1500
rugby 1500
pitch 2000
fixture 3500
fixtures 3500
kit 2000
nil 3000
premier 3500

# places
UK 400
London 500
England 600
British 700
Britain 900
Scotland 900
Wales 1000
Ireland 1100
Manchester 1300
Birmingham 1500
Liverpool 1500
Edinburgh 1500
Glasgow 1500
Leeds 1600
Bristol 1700
Sheffield 1900
Newcastle 1900
Cardiff 2000
Belfast 2000
Nottingham 2200
Leicester 2300
Brighton 2300
Southampton 2500
Portsmouth 2600
Aberdeen 2700
Swansea 3000
Coventry 3000
Bradford 3000
Plymouth 3000
Dundee 3200
Derby 3200
Norwich 3200
Exeter 3300
Bournemouth 3400
Sunderland 3500
Hull 3500
Blackpool 3800
Stoke 3800
Preston 3800
Middlesbrough 4000
Wolverhampton 4000
Luton 4000
Swindon 4000
Ipswich 4000
Yorkshire 2500
Kent 3000
Essex 3000
Cornwall 3000
Devon 3000
Midlands 3000
Sussex 3200
Surrey 3200
Lancashire 3200
Dorset 3500
Norfolk 3500
Suffolk 3600
Somerset 3600
Cumbria 4000
Thames 3000
Westminster 3000
Wimbledon 3200
Wembley 3300
Tesco 2000
Sainsbury's 2500
Asda 3000
Aldi 3000
Lidl 3000
Morrisons 3500
Greggs 4000
Argos 4000

# first names
Alfie 3000
Archie 3000
Poppy 3000
Isla 3000
Callum 3000
Gemma 3000
Nicola 3000
Freya 3200
Evie 3200
Rosie 3200
Gareth 3200
Hayley 3200
Tracey 3200
Millie 3400
Phoebe 3400
Kieran 3500
Kirsty 3500
Nigel 3500
Rhys 3500
Zara 3500
Declan 3600
Harriet 3600
Imogen 3800
Alistair 3800
Niall 3800
Gillian 3800
Angus 4000
Ewan 4000
Clive 4000
Siobhan 4000
Niamh 4000
Lorraine 4000
Maureen 4200
Sheila 4200
Rupert 4200
Hamish 4500
Pippa 4500
"""

# American-only words: moved to the end of the UK list (kept, but ranked last).
_US_ONLY = """
mom moms mom's mommy y'all gotten thru
sidewalk sidewalks crosswalk freeway downtown railroad
diaper diapers faucet flashlight zipper sneakers stroller pacifier ladybug
trash garbage elevator mailbox paycheck condo cellphone
candy soda oatmeal takeout carryout entree
zucchini eggplant cilantro arugula
gasoline vacation
kindergarten sophomore freshman Thanksgiving
"""


def _parse_pairs(text: str) -> dict[str, str]:
    """Parse the ``us uk`` spelling table and check it is well formed."""
    pairs: dict[str, str] = {}
    for line_number, line in enumerate(text.splitlines(), 1):
        line = line.split("#", 1)[0].strip()
        if not line:
            continue
        parts = line.split()
        if len(parts) != 2:
            raise ValueError(f"spelling table line {line_number}: expected 'us uk', got {line!r}")
        us, uk = parts
        if not all(ENTRY_PATTERN.fullmatch(word) and word.islower() for word in parts):
            raise ValueError(f"spelling table line {line_number}: lower-case entries only: {line!r}")
        if us == uk:
            raise ValueError(f"spelling table line {line_number}: identical spellings: {line!r}")
        if us in pairs:
            raise ValueError(f"spelling table line {line_number}: {us!r} listed twice")
        pairs[us] = uk
    clash = sorted(set(pairs) & set(pairs.values()))
    if clash:
        raise ValueError(f"spelling table: words on both sides: {', '.join(clash)}")
    return pairs


def _parse_uk_words(text: str) -> list[tuple[str, int | str]]:
    """Parse the ``word position`` table of British words."""
    words: list[tuple[str, int | str]] = []
    seen: set[str] = set()
    for line_number, line in enumerate(text.splitlines(), 1):
        line = line.split("#", 1)[0].strip()
        if not line:
            continue
        parts = line.split()
        if len(parts) != 2:
            raise ValueError(f"UK word table line {line_number}: expected 'word position', got {line!r}")
        word, position = parts
        if not ENTRY_PATTERN.fullmatch(word):
            raise ValueError(f"UK word table line {line_number}: invalid entry {word!r}")
        if word.lower() in seen:
            raise ValueError(f"UK word table line {line_number}: {word!r} listed twice")
        seen.add(word.lower())
        if position.isdigit() and int(position) >= 1:
            words.append((word, int(position)))
        elif position.startswith("after:") and len(position) > len("after:"):
            words.append((word, position[len("after:"):]))
        else:
            raise ValueError(f"UK word table line {line_number}: bad position {position!r}")
    return words


UK_SPELLINGS: dict[str, str] = _parse_pairs(_SPELLING_PAIRS)
UK_WORDS: list[tuple[str, int | str]] = _parse_uk_words(_UK_WORDS)
US_ONLY: tuple[str, ...] = tuple(_US_ONLY.split())


# ---------------------------------------------------------------------------
# Fragments -> US list
# ---------------------------------------------------------------------------

@dataclass
class FragmentStats:
    """What one fragment file contributed."""

    name: str
    band: int
    entries: int = 0
    new: int = 0
    duplicates: int = 0
    rejected: list[tuple[int, str]] = field(default_factory=list)


@dataclass
class UsList:
    """The US word list and how it came about."""

    words: list[str]
    fragments: list[FragmentStats]
    # band -> (first rank, last rank), 1-based; bands without new entries are left out
    band_ranks: dict[int, tuple[int, int]]
    # (spelling written, other spellings dropped) for entries listed in more than one letter case
    case_merged: list[tuple[str, list[str]]]


def find_fragments(directory: Path) -> list[Path]:
    """Return the fragment files in file-name order; refuse misnamed ``.txt`` files."""
    text_files = sorted(path for path in directory.iterdir() if path.suffix == ".txt")
    stray = [path.name for path in text_files if not FRAGMENT_NAME.fullmatch(path.name)]
    if stray:
        raise SystemExit("error: not a fragment name (<band>-<nn>-<theme>.txt): " + ", ".join(stray))
    if not text_files:
        raise SystemExit(f"error: no fragment files in {directory}")
    return text_files


def build_us(directory: Path) -> UsList:
    """Merge the fragments into the US word list (see the module docstring for the order)."""
    first_spelling: dict[str, str] = {}   # lower-case key -> spelling of the kept occurrence
    spellings: dict[str, list[str]] = {}  # lower-case key -> every distinct spelling seen
    order: list[str] = []                 # keys in rank order
    fragments: list[FragmentStats] = []
    band_ranks: dict[int, tuple[int, int]] = {}

    def band_of(path: Path) -> int:
        return int(path.name[0])

    for band, paths in groupby(find_fragments(directory), key=band_of):
        # (position inside the band, fragment order, entry, stats of its fragment)
        candidates: list[tuple[Fraction, int, str, FragmentStats]] = []
        for fragment_order, path in enumerate(paths):
            stats = FragmentStats(path.name, band)
            fragments.append(stats)
            fresh: list[str] = []
            in_fragment: set[str] = set()
            with path.open(encoding="utf-8") as handle:
                for line_number, raw in enumerate(handle, 1):
                    entry = raw.strip()
                    if not entry or entry.startswith("#"):
                        continue
                    stats.entries += 1
                    if not ENTRY_PATTERN.fullmatch(entry):
                        stats.rejected.append((line_number, entry))
                        continue
                    key = entry.lower()
                    known = spellings.setdefault(key, [])
                    if entry not in known:
                        known.append(entry)
                    if key in first_spelling or key in in_fragment:
                        stats.duplicates += 1
                        continue
                    in_fragment.add(key)
                    fresh.append(entry)
            for index, entry in enumerate(fresh):
                candidates.append((Fraction(2 * index + 1, 2 * len(fresh)), fragment_order, entry, stats))

        candidates.sort(key=lambda candidate: candidate[:2])
        first_rank = len(order) + 1
        for _, _, entry, stats in candidates:
            key = entry.lower()
            if key in first_spelling:  # listed by two fragments of this band
                stats.duplicates += 1
                continue
            first_spelling[key] = entry
            order.append(key)
            stats.new += 1
        if len(order) >= first_rank:
            band_ranks[band] = (first_rank, len(order))

    words: list[str] = []
    case_merged: list[tuple[str, list[str]]] = []
    for key in order:
        written = key if key in spellings[key] else first_spelling[key]
        words.append(written)
        if len(spellings[key]) > 1:
            case_merged.append((written, [spelling for spelling in spellings[key] if spelling != written]))
    return UsList(words, fragments, band_ranks, case_merged)


# ---------------------------------------------------------------------------
# UK derivation
# ---------------------------------------------------------------------------

@dataclass
class UkStats:
    """What the UK mapping changed."""

    respelled: int = 0
    unused_pairs: list[str] = field(default_factory=list)
    inserted: int = 0
    promoted: int = 0
    already_higher: int = 0
    moved_down: int = 0
    missing_us_only: list[str] = field(default_factory=list)


def derive_uk(us_words: list[str]) -> tuple[list[str], UkStats]:
    """Derive the UK list from the US list with the tables above."""
    stats = UkStats()
    us_index = {word.lower(): index for index, word in enumerate(us_words)}

    problems = sorted(uk for uk in UK_SPELLINGS.values() if uk in us_index)
    if problems:
        raise SystemExit("error: UK spellings found in the US fragments: " + ", ".join(problems))

    # Every word gets a sort key; the UK list is the words ordered by key.
    keys: dict[str, float] = {}
    spelling: dict[str, str] = {}
    for index, word in enumerate(us_words):
        respelled = UK_SPELLINGS.get(word, word)
        if respelled != word:
            stats.respelled += 1
        keys[respelled.lower()] = float(index)
        spelling[respelled.lower()] = respelled
    stats.unused_pairs = sorted(us for us in UK_SPELLINGS if us not in us_index)

    tail = float(len(us_words) + len(UK_WORDS))
    for word in US_ONLY:
        key = UK_SPELLINGS.get(word, word).lower()
        if key not in keys:
            stats.missing_us_only.append(word)
            continue
        keys[key] += tail
        stats.moved_down += 1

    for order, (word, position) in enumerate(UK_WORDS):
        if isinstance(position, int):
            target = position - 1.5
        else:
            anchor = position.lower()
            if anchor not in us_index:
                raise SystemExit(f"error: UK word {word!r}: anchor {position!r} is not in the US list")
            target = us_index[anchor] + 0.5
        target += order * 1e-6  # keeps table order among words with the same position
        key = word.lower()
        if key not in keys:
            keys[key] = target
            spelling[key] = word
            stats.inserted += 1
        elif target < keys[key]:
            keys[key] = target
            stats.promoted += 1
        else:
            stats.already_higher += 1

    ordered = sorted(keys, key=keys.__getitem__)
    return [spelling[key] for key in ordered], stats


# ---------------------------------------------------------------------------
# Output
# ---------------------------------------------------------------------------

def count_for_rank(rank: int) -> int:
    """round(20000000 / (rank + 2.7)), computed in exact integer arithmetic."""
    denominator = 10 * rank + 27
    return (2 * 200_000_000 + denominator) // (2 * denominator)


def render(words: list[str], region: str) -> str:
    """Return the complete file text for one word list."""
    lines = [HEADER.format(region=region)]
    lines.extend(f"{word}\t{count_for_rank(rank)}" for rank, word in enumerate(words, 1))
    return "\n".join(lines) + "\n"


def validate(us_words: list[str], uk_words: list[str], uk_stats: UkStats) -> list[str]:
    """Return a list of problems that make the build unusable (empty if fine)."""
    errors: list[str] = []
    for name, words in (("en-US", us_words), ("en-GB", uk_words)):
        if len(words) < MIN_ENTRIES:
            errors.append(f"{name}: {len(words)} entries, need at least {MIN_ENTRIES}")
        lowered = [word.lower() for word in words]
        if len(set(lowered)) != len(lowered):
            errors.append(f"{name}: contains duplicate entries")
        bad = [word for word in words if not ENTRY_PATTERN.fullmatch(word)]
        if bad:
            errors.append(f"{name}: invalid entries: {', '.join(bad[:10])}")
        counts = [count_for_rank(rank) for rank in range(1, len(words) + 1)]
        if any(later > earlier for earlier, later in zip(counts, counts[1:])):
            errors.append(f"{name}: counts are not non-increasing")

    us_set = {word.lower() for word in us_words}
    uk_set = {word.lower() for word in uk_words}
    uk_in_us = sorted(uk for uk in UK_SPELLINGS.values() if uk in us_set)
    us_in_uk = sorted(us for us in UK_SPELLINGS if us in uk_set)
    if uk_in_us:
        errors.append("en-US contains UK spellings: " + ", ".join(uk_in_us))
    if us_in_uk:
        errors.append("en-GB contains US spellings: " + ", ".join(us_in_uk))

    if len(UK_SPELLINGS) < MIN_SPELLING_PAIRS:
        errors.append(f"spelling table has {len(UK_SPELLINGS)} pairs, need at least {MIN_SPELLING_PAIRS}")
    if uk_stats.respelled < MIN_SPELLING_PAIRS:
        errors.append(f"only {uk_stats.respelled} spelling pairs matched a word, need at least {MIN_SPELLING_PAIRS}")
    if uk_stats.missing_us_only:
        errors.append("US_ONLY words missing from the US list: " + ", ".join(uk_stats.missing_us_only))
    return errors


def main(argv: list[str] | None = None) -> int:
    """Build both lists, print the totals and write or check the files; return the exit code."""
    parser = argparse.ArgumentParser(description="Build the en-US and en-GB starter word lists.")
    parser.add_argument("--out-dir", type=Path, default=DEFAULT_OUT_DIR,
                        help=f"output folder (default: {DEFAULT_OUT_DIR})")
    parser.add_argument("--check", action="store_true",
                        help="write nothing; exit 1 if the files on disk differ from the build")
    parser.add_argument("--verbose", action="store_true",
                        help="list per-fragment numbers, all rejected entries and all unused spelling pairs")
    args = parser.parse_args(argv)

    us = build_us(HERE)
    uk_words, uk_stats = derive_uk(us.words)

    total_entries = sum(fragment.entries for fragment in us.fragments)
    total_duplicates = sum(fragment.duplicates for fragment in us.fragments)
    rejected = [(fragment.name, line, entry) for fragment in us.fragments for line, entry in fragment.rejected]

    if args.verbose:
        print(f"{'fragment':<40}{'entries':>9}{'new':>7}{'dupes':>7}{'rejected':>10}")
        for fragment in us.fragments:
            print(f"{fragment.name:<40}{fragment.entries:>9}{fragment.new:>7}"
                  f"{fragment.duplicates:>7}{len(fragment.rejected):>10}")
        print()

    print(f"fragments read:           {len(us.fragments)}")
    print(f"entries read:             {total_entries}")
    print(f"duplicates removed:       {total_duplicates}")
    print(f"entries rejected:         {len(rejected)}")
    for name, line, entry in rejected if args.verbose else rejected[:20]:
        print(f"  rejected {name}:{line}: {entry!r}")
    if len(rejected) > 20 and not args.verbose:
        print(f"  ... {len(rejected) - 20} more (use --verbose)")
    print(f"case variants merged:     {len(us.case_merged)}"
          + (" (" + ", ".join(f"{written} not {'/'.join(dropped)}" for written, dropped in us.case_merged) + ")"
             if us.case_merged else ""))
    for band, (first, last) in sorted(us.band_ranks.items()):
        print(f"band {band}:                   ranks {first}-{last} ({last - first + 1} entries)")
    print(f"spelling pairs in table:  {len(UK_SPELLINGS)}")
    print(f"spelling pairs applied:   {uk_stats.respelled}")
    if uk_stats.unused_pairs:
        shown = uk_stats.unused_pairs if args.verbose else uk_stats.unused_pairs[:20]
        print(f"  {len(uk_stats.unused_pairs)} unused pairs (US word not in the fragments): " + ", ".join(shown)
              + (" ..." if len(shown) < len(uk_stats.unused_pairs) else ""))
    print(f"UK words inserted:        {uk_stats.inserted}")
    print(f"UK words promoted:        {uk_stats.promoted}")
    print(f"UK words already higher:  {uk_stats.already_higher}")
    print(f"US-only words moved down: {uk_stats.moved_down}")
    print(f"en-US entries:            {len(us.words)}")
    print(f"en-GB entries:            {len(uk_words)}")

    errors = validate(us.words, uk_words, uk_stats)
    if errors:
        for error in errors:
            print(f"error: {error}", file=sys.stderr)
        return 1

    outputs = (
        (args.out_dir / "en-US.txt", render(us.words, "US")),
        (args.out_dir / "en-GB.txt", render(uk_words, "UK")),
    )
    if args.check:
        stale = [path for path, text in outputs
                 if not path.is_file() or path.read_bytes() != text.encode("utf-8")]
        for path in stale:
            print(f"error: {path} is missing or out of date", file=sys.stderr)
        if not stale:
            print("check: both files are up to date")
        return 1 if stale else 0

    args.out_dir.mkdir(parents=True, exist_ok=True)
    for path, text in outputs:
        path.write_bytes(text.encode("utf-8"))
        print(f"wrote {path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
