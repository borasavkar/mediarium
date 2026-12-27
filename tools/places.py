"""
Makes src/Mediarium/Tools/Places/places.txt.gz, the list the app uses to turn a photo's GPS position into a place
name without going online.

    python tools/places.py <folder>

The folder holds cities1000.zip and admin1CodesASCII.txt from https://download.geonames.org/export/dump/ (GeoNames,
CC BY 4.0) and countries.txt ("TR<tab>Türkiye", the country names in Turkish).

Lines: "#country" or "##province" (Turkey) starts a region, then "name<tab>latitude<tab>longitude" for each place in it (1/1000 degree).
In Turkey a place is its district and the region is the province; elsewhere the city and the country.
"""
import collections, gzip, math, os, sys, zipfile

src = sys.argv[1]
out = os.path.join(os.path.dirname(__file__), '..', 'src', 'Mediarium', 'Tools', 'Places', 'places.txt.gz')
country = dict(l.rstrip('\n').split('\t') for l in open(os.path.join(src, 'countries.txt'), encoding='utf-8') if l.strip())
admin1 = {}
for l in open(os.path.join(src, 'admin1CodesASCII.txt'), encoding='utf-8'):
    if l.strip(): admin1[l.split('\t')[0]] = l.split('\t')[1]
PROVINCE = {'Istanbul': 'İstanbul', 'Canakkale': 'Çanakkale'}
country['US'] = 'ABD'

# Districts in the middle of the three big cities that GeoNames only has as areas, not as points.
DISTRICTS = {
    'İstanbul': [('Kadıköy', 40.990, 29.028), ('Kadıköy', 40.970, 29.065), ('Beşiktaş', 41.043, 29.007), ('Beşiktaş', 41.078, 29.030), ('Beyoğlu', 41.034, 28.977),
                 ('Eyüpsultan', 41.048, 28.934), ('Kartal', 40.889, 29.186), ('Tuzla', 40.816, 29.303), ('Sarıyer', 41.167, 29.057), ('Bakırköy', 40.980, 28.872),
                 ('Bakırköy', 40.961, 28.824), ('Avcılar', 40.980, 28.717), ('Bayrampaşa', 41.035, 28.912), ('Kağıthane', 41.080, 28.975), ('Gaziosmanpaşa', 41.063, 28.912)],
    'Ankara': [('Yenimahalle', 39.966, 32.811), ('Keçiören', 39.979, 32.866), ('Altındağ', 39.942, 32.865), ('Sincan', 39.967, 32.584)],
    'İzmir': [('Balçova', 38.389, 27.050), ('Narlıdere', 38.394, 27.000), ('Güzelbahçe', 38.371, 26.889), ('Beydağ', 38.087, 28.210)],
}
# A quarter GeoNames has instead of its district.
QUARTER = {
    'İstanbul': {'Zekeriya': 'Sarıyer', 'Güngören Merter': 'Güngören', 'Merter Keresteciler': 'Güngören', 'Bebek': 'Beşiktaş', 'Etiler': 'Beşiktaş', 'Levent': 'Beşiktaş',
                 'Kuruçeşme': 'Beşiktaş', 'Yıldız': 'Beşiktaş', 'Kemerburgaz': 'Eyüpsultan', 'İçmeler': 'Tuzla'},
    'Ankara': {'Batikent': 'Yenimahalle', 'Etlik': 'Keçiören', 'İncirli': 'Keçiören'},
}
# Cities that have a Turkish name.
TURKISH = {
    'GR': {'Athens': 'Atina', 'Thessaloníki': 'Selanik', 'Thessaloniki': 'Selanik', 'Chios': 'Sakız', 'Mytilene': 'Midilli', 'Mytilíni': 'Midilli', 'Rhodes': 'Rodos', 'Ródos': 'Rodos', 'Kos': 'İstanköy', 'Komotiní': 'Gümülcine', 'Xánthi': 'İskeçe', 'Alexandroupoli': 'Dedeağaç', 'Alexandroúpoli': 'Dedeağaç', 'Kavála': 'Kavala'},
    'CY': {'Nicosia': 'Lefkoşa', 'Kyrenia': 'Girne', 'Famagusta': 'Gazimağusa', 'Morfou': 'Güzelyurt', 'Mórfou': 'Güzelyurt', 'Larnaca': 'Larnaka', 'Paphos': 'Baf'},
    'GB': {'London': 'Londra'}, 'AT': {'Vienna': 'Viyana'}, 'CZ': {'Prague': 'Prag'}, 'HU': {'Budapest': 'Budapeşte'}, 'PL': {'Warsaw': 'Varşova'}, 'PT': {'Lisbon': 'Lizbon'},
    'IT': {'Rome': 'Roma', 'Milan': 'Milano', 'Venice': 'Venedik', 'Florence': 'Floransa', 'Naples': 'Napoli', 'Turin': 'Torino', 'Genoa': 'Cenova'},
    'DE': {'Munich': 'Münih', 'Cologne': 'Köln'}, 'BE': {'Brussels': 'Brüksel'}, 'CH': {'Geneva': 'Cenevre', 'Genève': 'Cenevre', 'Zürich': 'Zürih'}, 'DK': {'Copenhagen': 'Kopenhag'},
    'FR': {'Nice': 'Nis', 'Marseille': 'Marsilya', 'Strasbourg': 'Strazburg'}, 'SE': {'Stockholm': 'Stokholm'}, 'RU': {'Moscow': 'Moskova', 'Saint Petersburg': 'St. Petersburg'}, 'UA': {'Kyiv': 'Kiev'},
    'RO': {'Bucharest': 'Bükreş'}, 'BG': {'Sofia': 'Sofya', 'Plovdiv': 'Filibe'}, 'RS': {'Belgrade': 'Belgrad'}, 'MK': {'Skopje': 'Üsküp'}, 'BA': {'Sarajevo': 'Saraybosna'}, 'XK': {'Pristina': 'Priştine'}, 'AL': {'Tirana': 'Tiran'},
    'GE': {'Tbilisi': 'Tiflis', 'Batumi': 'Batum'}, 'AZ': {'Baku': 'Bakü'}, 'AM': {'Yerevan': 'Erivan'}, 'EG': {'Cairo': 'Kahire', 'Alexandria': 'İskenderiye'}, 'CN': {'Beijing': 'Pekin', 'Shanghai': 'Şanghay'}, 'JP': {'Tokyo': 'Tokyo'},
    'IL': {'Jerusalem': 'Kudüs'}, 'PS': {'Jerusalem': 'Kudüs', 'East Jerusalem': 'Kudüs'}, 'SA': {'Mecca': 'Mekke', 'Makkah': 'Mekke', 'Medina': 'Medine', 'Madinah': 'Medine', 'Jeddah': 'Cidde'}, 'SY': {'Damascus': 'Şam', 'Aleppo': 'Halep'}, 'IQ': {'Baghdad': 'Bağdat', 'Mosul': 'Musul', 'Kirkuk': 'Kerkük'},
    'IR': {'Tehran': 'Tahran', 'Tabriz': 'Tebriz'}, 'US': {'New York City': 'New York'},
}

P = collections.namedtuple('P', 'name lat lon code country a1 a2 pop')
with zipfile.ZipFile(os.path.join(src, 'cities1000.zip')) as z:
    rows = [l.split('\t') for l in z.read('cities1000.txt').decode('utf-8').split('\n') if l]
places = [P(r[1].strip(), float(r[4]), float(r[5]), r[7], r[8], r[10], r[11], int(r[14] or 0)) for r in rows
          if r[7] not in ('PPLQ', 'PPLH', 'PPLW', 'PPLCH')]  # not the abandoned ones

def km(a, b):
    x = math.radians(b.lon - a.lon) * math.cos(math.radians((a.lat + b.lat) / 2)); y = math.radians(b.lat - a.lat)
    return 6371 * math.hypot(x, y)

area = collections.defaultdict(list)
for p in places:
    if p.a2: area[p.country, p.a1, p.a2].append(p)

def turkish_province(p):
    n = admin1.get(f'TR.{p.a1}', '').removesuffix(' Province')
    return PROVINCE.get(n, n)

big = collections.defaultdict(list)
for p in places:
    if p.code != 'PPLX' and p.pop >= 300000: big[p.country].append(p)

regions = collections.defaultdict(list)
provinces = {turkish_province(p) for p in places if p.country == 'TR'}
for province, list_ in DISTRICTS.items():
    regions[province] += [(n, round(a * 1000), round(o * 1000)) for n, a, o in list_]
for p in places:
    near = area.get((p.country, p.a1, p.a2), [])
    if p.country == 'TR':
        region = turkish_province(p)
        seat = [q for q in near if q.code == 'PPLA2'] or sorted((q for q in near if q.code != 'PPLX' and q.pop >= 10000), key=lambda q: -q.pop)
        if p.code == 'PPLA' or any(q.code == 'PPLA' for q in near) and not any(q.code == 'PPLA2' for q in near): name = region
        else: name = seat[0].name if seat else p.name
        name = QUARTER.get(region, {}).get(name, name)
    else:
        if p.pop < 5000 and p.code not in ('PPLA', 'PPLA2', 'PPLC', 'PPLX'): continue
        region = country.get(p.country, '')
        name = p.name
        # Part of a big city, or grown together with it: the city.
        city = [q for q in big[p.country] if q.pop > p.pop and q.a1 == p.a1 and km(p, q) < 0.007 * math.sqrt(q.pop)]
        if not city and p.code == 'PPLX': city = [q for q in near if q.code != 'PPLX' and q.pop > p.pop and km(p, q) < 25]
        if city: name = max(city, key=lambda q: q.pop).name
        name = TURKISH.get(p.country, {}).get(name, name)
    if region: regions[region].append((name, round(p.lat * 1000), round(p.lon * 1000)))

os.makedirs(os.path.dirname(out), exist_ok=True)
text = '\n'.join(('##' if r in provinces else '#') + r + '\n' + '\n'.join(f'{n}\t{a}\t{o}' for n, a, o in sorted(set(v))) for r, v in sorted(regions.items()))
with open(out, 'wb') as f, gzip.GzipFile(fileobj=f, mode='wb', compresslevel=9, mtime=0, filename='') as g: g.write(text.encode('utf-8'))
print(sum(map(len, regions.values())), 'places,', len(regions), 'regions,', os.path.getsize(out), 'bytes')
