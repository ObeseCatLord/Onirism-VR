package main

// A minimal reader/writer for Steam's text KeyValues (VDF) files, enough to set
// one app's launch options in userdata/<id>/config/localconfig.vdf.

import (
	"errors"
	"strings"
)

type vdfNode struct {
	key        string
	value      string     // A leaf's value.
	children   []*vdfNode // A section's entries (nil for a leaf).
	section    bool
	start, end int // Value span for a leaf, closing brace offset for a section.
}

func vdfParse(text string) (*vdfNode, error) {
	p := &vdfParser{s: text}
	root := &vdfNode{section: true}
	if err := p.entries(root, true); err != nil {
		return nil, err
	}
	return root, nil
}

type vdfParser struct {
	s string
	i int
}

func (p *vdfParser) skip() {
	for p.i < len(p.s) {
		c := p.s[p.i]
		if c == ' ' || c == '\t' || c == '\r' || c == '\n' {
			p.i++
		} else if strings.HasPrefix(p.s[p.i:], "//") {
			for p.i < len(p.s) && p.s[p.i] != '\n' {
				p.i++
			}
		} else if strings.HasPrefix(p.s[p.i:], "\xef\xbb\xbf") {
			p.i += 3
		} else {
			return
		}
	}
}

func (p *vdfParser) str() (string, error) {
	p.skip()
	if p.i >= len(p.s) || p.s[p.i] != '"' {
		return "", errors.New("vdf: expected a quoted string")
	}
	p.i++
	var b strings.Builder
	for p.i < len(p.s) {
		c := p.s[p.i]
		if c == '\\' && p.i+1 < len(p.s) {
			b.WriteByte(c)
			b.WriteByte(p.s[p.i+1])
			p.i += 2
			continue
		}
		if c == '"' {
			p.i++
			return b.String(), nil // Escapes are kept as written (round trip).
		}
		b.WriteByte(c)
		p.i++
	}
	return "", errors.New("vdf: unterminated string")
}

func (p *vdfParser) entries(into *vdfNode, top bool) error {
	for {
		p.skip()
		if p.i >= len(p.s) {
			if top {
				return nil
			}
			return errors.New("vdf: unexpected end")
		}
		if p.s[p.i] == '}' {
			if top {
				return errors.New("vdf: unbalanced }")
			}
			into.end = p.i
			p.i++
			return nil
		}
		key, err := p.str()
		if err != nil {
			return err
		}
		p.skip()
		if p.i < len(p.s) && p.s[p.i] == '{' {
			p.i++
			n := &vdfNode{key: key, section: true}
			if err := p.entries(n, false); err != nil {
				return err
			}
			into.children = append(into.children, n)
			continue
		}
		start := p.i
		value, err := p.str()
		if err != nil {
			return err
		}
		into.children = append(into.children, &vdfNode{key: key, value: value, start: start, end: p.i})
	}
}

// child finds an entry by key, case-insensitively as Steam does.
func (n *vdfNode) child(key string) *vdfNode {
	for _, c := range n.children {
		if strings.EqualFold(c.key, key) {
			return c
		}
	}
	return nil
}

func (n *vdfNode) path(keys ...string) *vdfNode {
	cur := n
	for _, k := range keys {
		if cur = cur.child(k); cur == nil || !cur.section {
			return nil
		}
	}
	return cur
}

func (n *vdfNode) leaf(key string) (*vdfNode, bool) {
	for _, c := range n.children {
		if strings.EqualFold(c.key, key) && !c.section {
			return c, true
		}
	}
	return nil, false
}

// vdfEscape escapes a value for writing (Steam escapes \ and ").
func vdfEscape(s string) string {
	return strings.NewReplacer(`\`, `\\`, `"`, `\"`).Replace(s)
}

func vdfUnescape(s string) string {
	return strings.NewReplacer(`\\`, `\`, `\"`, `"`).Replace(s)
}
