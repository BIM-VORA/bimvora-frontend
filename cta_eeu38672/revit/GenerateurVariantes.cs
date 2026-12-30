// Génère les CTA TROX : soit un .rfa par fiche, soit UN seul CTA.rfa multi-types.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

namespace CtaFamille
{
    class GenerateurVariantes
    {
        readonly Application rvt;
        readonly Journal journal;
        readonly string reference;
        readonly string dossierSortie;
        readonly string jsonPath;
        readonly bool multiTypes;
        readonly bool appendTypes;
        readonly bool updateTypes;
        readonly string fichierUnique;

        public GenerateurVariantes(Application rvt)
        {
            this.rvt = rvt;
            string job = Path.Combine(Path.GetDirectoryName(typeof(GenerateurVariantes).Assembly.Location), "job.txt");
            string[] lignes = File.ReadAllLines(job);
            // VARIANTES | VARIANTES_MULTI | VARIANTES_APPEND | VARIANTES_UPDATE
            // 1: famille de référence .rfa  (ou CTA partiel si APPEND/UPDATE)
            // 2: dossier de sortie  (ou chemin CTA.rfa si MULTI/APPEND/UPDATE)
            // 3: journal
            // 4: variantes_bioexpert_c.json
            string mode = lignes[0].Trim();
            updateTypes = mode.Equals("VARIANTES_UPDATE", StringComparison.OrdinalIgnoreCase);
            multiTypes = mode.Equals("VARIANTES_MULTI", StringComparison.OrdinalIgnoreCase)
                      || mode.Equals("VARIANTES_APPEND", StringComparison.OrdinalIgnoreCase)
                      || updateTypes;
            appendTypes = mode.Equals("VARIANTES_APPEND", StringComparison.OrdinalIgnoreCase);
            reference = lignes[1];
            if (multiTypes)
            {
                fichierUnique = lignes[2];
                dossierSortie = Path.GetDirectoryName(fichierUnique);
            }
            else
            {
                fichierUnique = null;
                dossierSortie = lignes[2];
            }
            journal = new Journal(lignes[3]);
            AvalerAvertissements.Journal = journal;
            jsonPath = lignes[4];
            try { File.Move(job, job + ".fait"); } catch { }
        }

        public void Executer()
        {
            try
            {
                if (!File.Exists(reference)) throw new FileNotFoundException("référence absente", reference);
                if (!File.Exists(jsonPath)) throw new FileNotFoundException("JSON absent", jsonPath);
                Directory.CreateDirectory(dossierSortie);
                List<Variante> variantes = LireJson(File.ReadAllText(jsonPath));
                journal.Ligne("référence " + reference);
                journal.Ligne("mode " + (updateTypes ? "UPDATE" : (appendTypes ? "APPEND" : (multiTypes ? "MULTI_TYPES" : "FICHIERS_SEPARES"))));
                journal.Ligne("variantes " + variantes.Count);
                if (multiTypes) GenererMulti(variantes);
                else
                {
                    int ok = 0;
                    foreach (Variante v in variantes)
                    {
                        try { GenererUne(v); ok++; }
                        catch (Exception ex) { journal.Ligne("ECHEC " + v.Id + " : " + ex.Message); }
                    }
                    journal.Ligne("OK " + ok + "/" + variantes.Count);
                }
                journal.Ligne("DONE");
            }
            catch (Exception ex)
            {
                journal.Ligne("FATAL " + ex);
            }
        }

        string BuildDir()
        {
            string dir = Path.Combine(
                Path.GetDirectoryName(typeof(GenerateurVariantes).Assembly.Location),
                "..", "cta_build");
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            return dir;
        }

        void GenererMulti(List<Variante> variantes)
        {
            Document doc = rvt.OpenDocumentFile(reference);
            try
            {
                FamilyManager fm = doc.FamilyManager;
                HashSet<string> existants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (FamilyType ft in fm.Types)
                {
                    if (ft != null && !string.IsNullOrEmpty(ft.Name))
                        existants.Add(ft.Name);
                }
                journal.Ligne("types existants " + existants.Count);

                int ok = 0;
                int ajoutes = 0;
                bool premierNouveau = true;
                for (int i = 0; i < variantes.Count; i++)
                {
                    Variante v = variantes[i];
                    bool deja = existants.Contains(v.TypeName);
                    if (appendTypes && deja)
                    {
                        journal.Ligne("SKIP " + v.TypeName);
                        ok++;
                        continue;
                    }

                    journal.Ligne("--- TYPE " + v.TypeName + " HT " + v.LongueurHt.ToString("0") + " mm ---");
                    using (Transaction t = new Transaction(doc, "Type " + v.TypeName))
                    {
                        FailureHandlingOptions opts = t.GetFailureHandlingOptions();
                        opts.SetFailuresPreprocessor(new AvalerAvertissements());
                        opts.SetClearAfterRollback(true);
                        t.SetFailureHandlingOptions(opts);
                        t.Start();

                        if (updateTypes && deja)
                        {
                            FamilyType cible = null;
                            foreach (FamilyType ft in fm.Types)
                            {
                                if (ft != null && string.Equals(ft.Name, v.TypeName, StringComparison.OrdinalIgnoreCase))
                                {
                                    cible = ft;
                                    break;
                                }
                            }
                            if (cible == null) throw new InvalidOperationException("type introuvable " + v.TypeName);
                            fm.CurrentType = cible;
                            journal.Ligne("MAJ " + v.TypeName);
                        }
                        else if (!appendTypes && !updateTypes && premierNouveau && ajoutes == 0)
                        {
                            if (fm.CurrentType != null) fm.RenameCurrentType(v.TypeName);
                            else fm.NewType(v.TypeName);
                        }
                        else
                        {
                            fm.NewType(v.TypeName);
                        }
                        premierNouveau = false;

                        Appliquer(fm, doc, v);
                        t.Commit();
                    }
                    existants.Add(v.TypeName);
                    ok++;
                    ajoutes++;
                    journal.Ligne("TYPE OK " + v.TypeName);
                    if (ajoutes % 5 == 0)
                    {
                        try
                        {
                            string chk = Path.Combine(BuildDir(), "CTA_checkpoint.rfa");
                            SaveAsOptions sco = new SaveAsOptions();
                            sco.OverwriteExistingFile = true;
                            sco.MaximumBackups = 1;
                            doc.SaveAs(chk, sco);
                            journal.Ligne("CHECKPOINT +" + ajoutes);
                        }
                        catch (Exception exChk) { journal.Ligne("checkpoint warn : " + exChk.Message); }
                    }
                }

                int nTypes = 0;
                foreach (FamilyType ft in fm.Types)
                {
                    if (ft == null || string.IsNullOrEmpty(ft.Name)) continue;
                    nTypes++;
                    journal.Ligne("TYPE PRESENT " + ft.Name);
                }
                journal.Ligne("types presents " + nTypes);

                string tmp = Path.Combine(BuildDir(), "CTA_build.rfa");
                SaveAsOptions so = new SaveAsOptions();
                so.OverwriteExistingFile = true;
                so.Compact = true;
                so.MaximumBackups = 1;
                doc.SaveAs(tmp, so);
                doc.Close(false);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(fichierUnique));
                    if (File.Exists(fichierUnique)) File.Delete(fichierUnique);
                    File.Copy(tmp, fichierUnique, true);
                    journal.Ligne("SAVED " + fichierUnique + "  " + (new FileInfo(fichierUnique).Length / 1024.0).ToString("0") + " Ko");
                }
                catch (Exception exCopy)
                {
                    string fallback = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Path.Combine(
                        Path.GetDirectoryName(typeof(GenerateurVariantes).Assembly.Location), ".."))), "CTA.rfa");
                    File.Copy(tmp, fallback, true);
                    journal.Ligne("copie cible ECHEC : " + exCopy.Message);
                    journal.Ligne("SAVED_FALLBACK " + fallback + "  " + (new FileInfo(fallback).Length / 1024.0).ToString("0") + " Ko");
                }
                journal.Ligne("OK " + ok + "/" + variantes.Count + " (ajoutes " + ajoutes + ")");
            }
            catch
            {
                try { if (doc != null && doc.IsValidObject) doc.Close(false); } catch { }
                throw;
            }
        }

        void GenererUne(Variante v)
        {
            journal.Ligne("--- " + v.Id + " " + v.Fichier + " HT " + v.LongueurHt.ToString("0") + " mm ---");
            Document doc = rvt.OpenDocumentFile(reference);
            try
            {
                FamilyManager fm = doc.FamilyManager;
                using (Transaction t = new Transaction(doc, "Variante " + v.Id))
                {
                    FailureHandlingOptions opts = t.GetFailureHandlingOptions();
                    opts.SetFailuresPreprocessor(new AvalerAvertissements());
                    opts.SetClearAfterRollback(true);
                    t.SetFailureHandlingOptions(opts);
                    t.Start();

                    if (fm.CurrentType != null) fm.RenameCurrentType(v.TypeName);
                    else fm.NewType(v.TypeName);

                    Appliquer(fm, doc, v);
                    doc.Regenerate();
                    t.Commit();
                }

                string sortie = Path.Combine(dossierSortie, v.Fichier);
                string tmp = Path.Combine(dossierSortie, Path.GetFileNameWithoutExtension(v.Fichier) + "_build.rfa");
                SaveAsOptions so = new SaveAsOptions();
                so.OverwriteExistingFile = true;
                so.Compact = true;
                so.MaximumBackups = 1;
                doc.SaveAs(tmp, so);
                doc.Close(false);
                if (File.Exists(sortie)) File.Delete(sortie);
                File.Move(tmp, sortie);
                journal.Ligne("SAVED " + sortie + "  " + (new FileInfo(sortie).Length / 1024.0).ToString("0") + " Ko");
            }
            catch
            {
                try { if (doc != null && doc.IsValidObject) doc.Close(false); } catch { }
                throw;
            }
        }

        static readonly HashSet<string> OuiNon = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Afficher_Sens_Air", "Afficher_Support",
            "Afficher_Porte_3", "Afficher_Porte_4", "Afficher_Hydraulique",
            "Afficher_Ouverture_Entree", "Afficher_Joue_Pleine_Entree",
            "Afficher_Ouverture_Sortie", "Afficher_Joue_Pleine_Sortie",
            "Afficher_Entree_Bout", "Afficher_Reprise_Bout", "Afficher_AN_Bout",
            "Afficher_Soufflage_Bout", "Afficher_Reprise_Toit", "Afficher_AN_Toit",
            "Afficher_Soufflage_Toit"
        };

        static void Appliquer(FamilyManager fm, Document doc, Variante v)
        {
            foreach (KeyValuePair<string, double> kv in v.Parametres)
            {
                if (OuiNon.Contains(kv.Key)) DefinirOuiNon(fm, kv.Key, kv.Value >= 0.5);
                else DefinirLongueur(fm, kv.Key, kv.Value);
            }

            DefinirTexte(fm, BuiltInParameter.ALL_MODEL_MODEL, v.NomCommercial);
            DefinirTexte(fm, BuiltInParameter.ALL_MODEL_DESCRIPTION, v.Description);
            DefinirTexte(fm, BuiltInParameter.ALL_MODEL_TYPE_COMMENTS,
                "BIO-EXPERT " + v.Id + " — " + v.TypeName + ". Caisson = fiche TROX ; registres selon configuration.");

            if (v.MasseKg.HasValue)
            {
                FamilyParameter masse = Chercher(fm, "Masse");
                if (masse != null && !masse.IsReadOnly)
                    fm.Set(masse, UnitUtils.ConvertToInternalUnits(v.MasseKg.Value, UnitTypeId.Kilograms));
            }
        }

        static void DefinirLongueur(FamilyManager fm, string nom, double mm)
        {
            FamilyParameter p = Chercher(fm, nom);
            if (p == null) return;
            if (p.IsReadOnly) return;
            fm.Set(p, mm / 304.8);
        }

        static void DefinirOuiNon(FamilyManager fm, string nom, bool valeur)
        {
            FamilyParameter p = Chercher(fm, nom);
            if (p == null || p.IsReadOnly) return;
            fm.Set(p, valeur ? 1 : 0);
        }

        static void DefinirTexte(FamilyManager fm, BuiltInParameter bip, string valeur)
        {
            try
            {
                FamilyParameter p = fm.get_Parameter(bip);
                if (p != null) fm.Set(p, valeur);
            }
            catch { }
        }

        static FamilyParameter Chercher(FamilyManager fm, string nom)
        {
            foreach (FamilyParameter p in fm.GetParameters())
                if (p.Definition != null && p.Definition.Name == nom) return p;
            return null;
        }

        static List<Variante> LireJson(string json)
        {
            List<Variante> liste = new List<Variante>();
            MatchArray(json, obj =>
            {
                Variante v = new Variante();
                v.Id = Champ(obj, "id");
                v.Fichier = Champ(obj, "fichier");
                v.TypeName = Champ(obj, "type_name");
                v.NomCommercial = Champ(obj, "nom_commercial");
                v.Description = Champ(obj, "description");
                v.LongueurHt = Nombre(obj, "longueur_ht");
                v.MasseKg = NombreOpt(obj, "masse_kg");
                v.Parametres = new Dictionary<string, double>();
                string bloc = SousObjet(obj, "parametres");
                if (bloc != null)
                {
                    foreach (Match m in Regex.Matches(bloc, "\"([^\"]+)\"\\s*:\\s*(-?[0-9]+(?:\\.[0-9]+)?)"))
                        v.Parametres[m.Groups[1].Value] = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                }
                if (!string.IsNullOrEmpty(v.TypeName) || !string.IsNullOrEmpty(v.Fichier))
                    liste.Add(v);
            });
            return liste;
        }

        static void MatchArray(string json, Action<string> onObj)
        {
            int i = json.IndexOf('[');
            if (i < 0) return;
            i++;
            while (i < json.Length)
            {
                while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
                if (i >= json.Length || json[i] == ']') break;
                if (json[i] != '{') { i++; continue; }
                int start = i, depth = 0;
                for (; i < json.Length; i++)
                {
                    if (json[i] == '{') depth++;
                    else if (json[i] == '}')
                    {
                        depth--;
                        if (depth == 0) { i++; break; }
                    }
                }
                onObj(json.Substring(start, i - start));
                while (i < json.Length && (json[i] == ',' || char.IsWhiteSpace(json[i]))) i++;
            }
        }

        static string Champ(string obj, string nom)
        {
            Match m = Regex.Match(obj, "\"" + Regex.Escape(nom) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            return m.Success ? Unescape(m.Groups[1].Value) : "";
        }

        static double Nombre(string obj, string nom)
        {
            Match m = Regex.Match(obj, "\"" + Regex.Escape(nom) + "\"\\s*:\\s*(-?[0-9]+(?:\\.[0-9]+)?)");
            return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        }

        static double? NombreOpt(string obj, string nom)
        {
            Match m = Regex.Match(obj, "\"" + Regex.Escape(nom) + "\"\\s*:\\s*(null|-?[0-9]+(?:\\.[0-9]+)?)");
            if (!m.Success || m.Groups[1].Value == "null") return null;
            return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        static string SousObjet(string obj, string nom)
        {
            Match m = Regex.Match(obj, "\"" + Regex.Escape(nom) + "\"\\s*:\\s*\\{");
            if (!m.Success) return null;
            int i = m.Index + m.Length - 1;
            int start = i, depth = 0;
            for (; i < obj.Length; i++)
            {
                if (obj[i] == '{') depth++;
                else if (obj[i] == '}')
                {
                    depth--;
                    if (depth == 0) return obj.Substring(start, i - start + 1);
                }
            }
            return null;
        }

        static string Unescape(string s)
        {
            return s.Replace("\\n", "\n").Replace("\\\"", "\"").Replace("\\\\", "\\");
        }

        class Variante
        {
            public string Id;
            public string Fichier;
            public string TypeName;
            public string NomCommercial;
            public string Description;
            public double LongueurHt;
            public double? MasseKg;
            public Dictionary<string, double> Parametres;
        }
    }
}
