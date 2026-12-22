using System;
using System.Collections.Generic;

namespace Dutchman.Export
{
    /// <summary>
    /// Follows the part's solid bodies from feature to feature. SolidWorks names a body after the last feature that
    /// changed it. SolidCraft keeps the name a body was made with, so a feature that picks bodies needs both names.
    /// </summary>
    public sealed class BodyNames
    {
        // From SolidWorks' present name to SolidCraft's.
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        private string _lost;

        /// <summary>It is certain that there is no body yet.</summary>
        public bool None { get { return _lost == null && _names.Count == 0; } }

        /// <summary>From here on it is not known for certain which bodies there are and what they are called.</summary>
        public void Lose(string why) { if (_lost == null) _lost = why; }

        /// <summary>A feature made a body of its own.</summary>
        public void Made(string feature)
        {
            if (_names.ContainsKey(feature)) throw new InvalidOperationException("two bodies are named " + feature);
            _names.Add(feature, feature);
        }

        /// <summary>
        /// SolidCraft's names of the bodies a feature changes, or null when it changes every body it meets, which is what
        /// SolidCraft does when no body is named.
        /// </summary>
        public JArr Targets(string feature, bool scoped, bool autoScope, IList<string> picked)
        {
            if (_lost == null && _names.Count == 0) throw new InvalidOperationException("there is no body before it");
            if (!scoped || autoScope)
            {
                if (_names.Count == 1) Rename(First(), feature);
                else Lose(feature + " can change several bodies");
                return null;
            }
            if (_lost != null) throw new InvalidOperationException("it changes picked bodies, and which they are is not known: " + _lost);
            if (picked.Count == 0 && _names.Count == 1) { Rename(First(), feature); return null; }
            if (picked.Count != 1) throw new InvalidOperationException("it changes " + picked.Count + " picked bodies, which is not translated");
            if (!_names.ContainsKey(picked[0] ?? "")) throw new InvalidOperationException("it changes the body " + picked[0] + ", which is not among the bodies made before it");
            string target = Rename(picked[0], feature);
            return _names.Count == 1 ? null : new JArr(target);
        }

        /// <summary>There is, for certain, more than one body.</summary>
        public bool Several { get { return _names.Count > 1; } }

        /// <summary>SolidCraft's name of the one body a feature changes, or null when it is not known for certain.</summary>
        public string Changed(string feature, string body)
        {
            if (_lost != null) return null;
            if (!_names.ContainsKey(body ?? "")) throw new InvalidOperationException("it changes the body " + body + ", which is not among the bodies made before it");
            return Rename(body, feature);
        }

        private string First() { foreach (string name in _names.Keys) return name; return null; }

        private string Rename(string from, string to)
        {
            string target = _names[from];
            _names.Remove(from);
            if (_names.ContainsKey(to)) throw new InvalidOperationException("two bodies are named " + to);
            _names.Add(to, target);
            return target;
        }
    }
}
