"""Artwork for one uninterrupted pane per physical console."""
def face(row):
    style,ink,accent=row[10],'#'+row[11],'#'+row[12]
    h=int(row[18])
    outline=row[19].replace(':',',')
    def trace(d,color,width,opacity=1):
        return f'<path d="{d}" stroke="{color}" stroke-width="{width}" fill="none" opacity="{opacity}"/>'
    def text(x,y,msg,size):
        return f'<text x="{x}" y="{y}" font-family="DejaVu Sans" font-weight="bold" text-anchor="middle" letter-spacing="2" font-size="{size}" fill="{ink}">{msg}</text>'
    art=f'''<svg xmlns="http://www.w3.org/2000/svg" width="640" height="{h}">
    <defs>
      <clipPath id="edge"><polygon points="{outline}"/></clipPath>
      <radialGradient id="glass" cx=".5" cy="1" r=".91">
        <stop stop-color="{accent}" stop-opacity=".32"/><stop offset=".63" stop-color="{accent}" stop-opacity=".08"/><stop offset="1" stop-color="#070c15"/>
      </radialGradient>
      <linearGradient id="shine" x2=".1" y2="1"><stop stop-color="#acc4d2" stop-opacity=".25"/><stop offset="1" stop-color="#90aaaa" stop-opacity="0"/></linearGradient>
      <pattern id="grid" width="25" height="20" patternUnits="userSpaceOnUse"><path d="M0 20V0H25" stroke="{ink}" opacity=".12" fill="none"/></pattern>
    </defs><g clip-path="url(#edge)">
    <rect width="640" height="{h}" fill="#030810"/><rect width="640" height="{h}" fill="url(#glass)"/>
    <rect width="640" height="{h}" fill="url(#grid)"/>'''
    if style=='armor':
        for side in (-1,1):
            art+=trace(f'M{320+side*82} 39l{side*10} 104',accent,2,.5)
            for i in range(4):
                x=320+side*(252+10*i)
                art+=trace(f'M{x} 145l{-side*13} -25',accent,6,1-i*.18)
    elif style=='reaper':
        for side in (-1,1):
            art+=trace(f'M320 16l{side*257} 20M{320+side*98} 46v110l{side*53} 45h{side*88}',accent,2,.6)
            for i in range(8):
                x=320+side*(108+10*i)
                art+=trace(f'M{x} 216l{-side*22} 53',ink,5,.85-i*.09)
    elif style=='reactor':
        # A single swept speed scale forms the crown of the binnacle.
        for i in range(57):
            x=320+(i-28)*8
            y=(x-320)**2*.00088+12
            art+=trace(f'M{x} {y}l{(320-x)*.014} {10 if i%4==0 else 5}',accent if i>44 else ink,3,.88)
        for side in (1,-1):
            art+=trace(f'M{320+side*127} {h-20}q{-side*32} -44 {-side*32} -108',accent,2,.6)
    elif style=='shell':
        for i in range(6):
            w=13+i*6
            art+=trace(f'M{320-w} {64+i*10}L320 {82+i*10}L{320+w} {64+i*10}',accent,4,.96-i*.12)
        for x in (24,616):art+=trace(f'M{x} 77v90',ink,5)
    elif style=='spy':
        for x in (170,320,470):art+=trace(f'M{x} 26v210',accent,2,.55)
        for x in (95,245,395,545):art+=f'<circle cx="{x}" cy="134" r="46" stroke="{ink}" stroke-width="1.5" fill="none" opacity=".22"/>'+trace(f'M{x-58} 134h20M{x+38} 134h20',ink,1.5,.3)
    elif style in ('nautical','dive','aqua'):
        for j in range(7):
            art+=trace(f'M0 {h-8-j*5}q80 -22 160 0t160 0t160 0t160 0',accent,1.6,.6-j*.06)
        if style=='nautical':
            for x in (212,428):art+=trace(f'M{x} 87v106',ink,2,.55)
    else:
        for i in range(5):
            y=12+i*7
            art+=trace(f'M10 {y}h135l22 20h306l22 -20h135',accent,3,.85-i*.15)
    for field in row[20].split():
        key,*values=field.split(':')
        x,y,w,t=map(int,values)
        label={'speed':'KM/H','health':'HULL' if style in ('nautical','wing','azure') else 'HP','heading':'HDG','weapon':'WEAPON','rocket':'↑ ROCKET','laser':'← LASER','smoke':'SMOKE →','emp':'↓ EMP'}[key]
        size=20 if style=='spy' else min(t*.195,w*1.34/len(label))
        art+=text(x+w/2,y+t*.226,label,round(size))
        for i in range(11):
            art+=trace(f'M{x+w*(.1+i*.08)} {y+t*.91}v{t*(.045 if i%5==0 else .02)}',ink,2,.68)
    art+=f'<path d="M0 0H640V{h*.24}Q240 {h*.06} 0 {h*.5}Z" fill="url(#shine)"/>'
    for stroke,width in [(accent,13),('#192126',10),('#050608',6)]:
        art+=f'<polygon points="{outline}" stroke="{stroke}" stroke-width="{width}" fill="none"/>'
    return art+'</g></svg>'

def digits():
    # 16 cells. Every label uses the same atlas, so adjacent glyphs batch in Unity.
    parts=['''<svg xmlns="http://www.w3.org/2000/svg" width="2048" height="192">
    <defs><filter id="halo" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="6"/></filter></defs>''']
    horizontal='M26 0L37 -9H91L102 0L91 9H37Z'
    vertical='M0 28L9 37V80L0 91L-9 80V37Z'
    shapes=[f'<path d="{horizontal}" transform="translate(0 {y})"/>' for y in (21,96,171)]
    shapes+=[f'<path d="{vertical}" transform="translate({x} {y})"/>' for y in (0,73) for x in (21,107)]
    for i,segments in enumerate(['acdefg','eg','abcef','abceg','bdeg','abcdg','abcdfg','aeg','abcdefg','abcdeg']):
        g=''.join(shapes[ord(c)-97] for c in segments)
        parts.append(f'<g transform="translate({128*i} 0)" fill="white"><g filter="url(#halo)" opacity=".7">{g}</g>{g}</g>')
    parts.append('<circle cx="1325" cy="47" r="23" stroke="white" stroke-width="14" fill="none"/></svg>')
    return ''.join(parts)
