// Famille paramétrique LOD 400 des CTA / extracteurs TROX BIO-EXPERT.
//
// Sources : DWG EEU38672 (identique au DXF du 03-07-2026, plus les annotations REPRISE / AIR NEUF /
// SOUFFLAGE) et trois photos de l'unité installée.
//
// Repère de la famille :
//   X = 0 sur la face de reprise (registre A2), X croît vers le soufflage (registre J).
//   Y = 0 au milieu de la largeur. Côté accès (portes, piquages batterie, coffret) en Y positif :
//   l'axe des piquages dépasse de ce bord sur le plan, et vu de ce côté la reprise est à droite,
//   comme sur les photos.
//   Z = 0 sous le bâti.
//
// Circulation d'air : reprise par A2 (bout X = 0), air neuf par A1 (registre de toiture),
// mélange, filtres B, batterie froide C, séparateur, batterie électrique D, ventilateurs F,
// filtres HEPA H, soufflage par J. L'unité n'a pas de rejet.
//
// Les cotes DXF de groupe 42 valent -1. Toutes les longueurs viennent de la géométrie.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;

namespace CtaFamille
{
    public class ApplicationCta : IExternalApplication
    {
        static bool fait;

        public Result OnStartup(UIControlledApplication app)
        {
            app.ControlledApplication.ApplicationInitialized += Demarrer;
            app.Idling += Attente;
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            return Result.Succeeded;
        }

        void Attente(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            UIApplication ui = sender as UIApplication;
            if (ui != null) Lancer(ui.Application);
        }

        void Demarrer(object sender, ApplicationInitializedEventArgs e)
        {
            Lancer(sender as Application);
        }

        static void Lancer(Application app)
        {
            if (fait || app == null) return;
            string job = Path.Combine(Path.GetDirectoryName(typeof(ApplicationCta).Assembly.Location), "job.txt");
            if (!File.Exists(job)) return;
            fait = true;
            string[] lignes = File.ReadAllLines(job);
            string mode = lignes.Length > 0 ? lignes[0].Trim() : "";
            if (mode.Equals("VARIANTES", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("VARIANTES_MULTI", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("VARIANTES_APPEND", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("VARIANTES_UPDATE", StringComparison.OrdinalIgnoreCase))
                new GenerateurVariantes(app).Executer();
            else if (mode.Equals("PIQUAGE", StringComparison.OrdinalIgnoreCase))
                new ConstructeurPiquage(app).Executer();
            else
                new Constructeur(app).Executer();
        }
    }

    // Supprime les avertissements, résout les erreurs qui ont une résolution, et journalise le reste.
    class AvalerAvertissements : IFailuresPreprocessor
    {
        public static Journal Journal;

        public FailureProcessingResult PreprocessFailures(FailuresAccessor acces)
        {
            bool resolu = false;
            foreach (FailureMessageAccessor f in acces.GetFailureMessages())
            {
                if (f.GetSeverity() == FailureSeverity.Warning)
                {
                    acces.DeleteWarning(f);
                    continue;
                }
                if (Journal != null) Journal.Ligne("erreur Revit : " + f.GetDescriptionText());
                if (f.HasResolutions())
                {
                    acces.ResolveFailure(f);
                    resolu = true;
                }
            }
            return resolu ? FailureProcessingResult.ProceedWithCommit : FailureProcessingResult.Continue;
        }
    }

    class Journal
    {
        readonly string chemin;
        public Journal(string chemin)
        {
            this.chemin = chemin;
            File.WriteAllText(chemin, "");
        }
        public void Ligne(string texte)
        {
            File.AppendAllText(chemin, DateTime.Now.ToString("HH:mm:ss") + "  " + texte + Environment.NewLine);
        }
    }

    // Plan de référence nommé, avec sa position le long de X, Y ou Z.
    class PlanRef
    {
        public string Nom;
        public char Axe;
        public double Mm;
        public double PiedExact;
        public ReferencePlane Plan;
        public double Pied { get { return PiedExact; } }
    }

    // Solide et plans sur lesquels ses faces doivent être verrouillées.
    class Solide
    {
        public string Nom;
        public Extrusion E;
        public List<PlanRef> Cibles;
    }

    class Constructeur
    {
        readonly Application rvt;
        readonly Journal journal;
        readonly string gabarit;
        readonly string sortie;
        readonly string dossierTraits;
        readonly string gabaritProjet;
        readonly string dossierTest;
        Document doc;
        FamilyManager fm;
        View vuePlan;
        View vueFace;
        double origineX;
        double origineY;
        readonly Dictionary<string, PlanRef> plans = new Dictionary<string, PlanRef>();
        readonly Dictionary<string, FamilyParameter> parametres = new Dictionary<string, FamilyParameter>();
        readonly Dictionary<string, Category> sousCats = new Dictionary<string, Category>();
        readonly Dictionary<string, FamilyParameter> materiaux = new Dictionary<string, FamilyParameter>();
        readonly List<Solide> solides = new List<Solide>();
        readonly Dictionary<string, Extrusion> nommes = new Dictionary<string, Extrusion>();
        readonly List<KeyValuePair<Element, string>> visibilites = new List<KeyValuePair<Element, string>>();
        FamilySymbol symboleEntree;
        FamilySymbol symboleSortie;
        readonly int[] compteurCotes = new int[3];
        int alignementsOk;
        int alignementsEchec;

        public Constructeur(Application rvt)
        {
            this.rvt = rvt;
            string job = Path.Combine(Path.GetDirectoryName(typeof(Constructeur).Assembly.Location), "job.txt");
            string[] lignes = File.ReadAllLines(job);
            gabarit = lignes[0];
            sortie = lignes[1];
            journal = new Journal(lignes[2]);
            AvalerAvertissements.Journal = journal;
            dossierTraits = lignes.Length > 3 ? lignes[3] : Path.GetDirectoryName(job);
            gabaritProjet = lignes.Length > 4 ? lignes[4] : "";
            dossierTest = lignes.Length > 5 ? lignes[5] : "";
            // Empêche un second lancement de Revit de reconstruire la famille.
            try { File.Move(job, job + ".fait"); } catch { }
        }

        static double MmPied(double mm) { return mm / 304.8; }
        static double PiedMm(double pied) { return pied * 304.8; }

        static FailureHandlingOptions Options(Transaction t)
        {
            FailureHandlingOptions opts = t.GetFailureHandlingOptions();
            opts.SetFailuresPreprocessor(new AvalerAvertissements());
            opts.SetClearAfterRollback(true);
            return opts;
        }

        public void Executer()
        {
            try
            {
                journal.Ligne("Revit " + rvt.VersionNumber + "  gabarit " + gabarit);
                doc = rvt.NewFamilyDocument(gabarit);
                fm = doc.FamilyManager;
                using (Transaction t = new Transaction(doc, "CTA EEU38672"))
                {
                    t.SetFailureHandlingOptions(Options(t));
                    t.Start();
                    PreparerVues();
                    CreerParametres();
                    CreerSousCategories();
                    CreerLignesSymboliques();
                    CreerPlans();
                    CreerGeometrie();
                    doc.Regenerate();
                    Contraindre();
                    doc.Regenerate();
                    // Textes REPRISE/SOUFFLAGE/AIR NEUF, flèches de sens d'air et logo TROX retirés à la demande.
                    AssocierVisibilites();
                    CreerConnecteurs();
                    TransactionStatus st = t.Commit();
                    journal.Ligne("transaction famille " + st);
                }
                // Enregistrement dès la fin de construction (les contrôles flexion/projet allongeaient trop le run).
                Enregistrer();
                journal.Ligne("DONE");
            }
            catch (Exception ex)
            {
                journal.Ligne("FATAL " + ex);
            }
        }

        // ------------------------------------------------------------------ vues
        void PreparerVues()
        {
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
            {
                if (v.IsTemplate) continue;
                if (v.ViewType == ViewType.FloorPlan && v.Name.IndexOf("Ref", StringComparison.OrdinalIgnoreCase) >= 0)
                    vuePlan = v;
                if (v.ViewType == ViewType.Elevation && v.Name == "Front")
                    vueFace = v;
            }
            if (vuePlan == null)
                vuePlan = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                    .First(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan);
            if (vueFace == null)
                vueFace = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                    .First(v => !v.IsTemplate && v.ViewType == ViewType.Elevation);
            journal.Ligne("plan=" + vuePlan.Name + " face=" + vueFace.Name);

            foreach (ReferencePlane rp in new FilteredElementCollector(doc).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>())
            {
                if (Math.Abs(rp.Normal.X) > 0.9 && Math.Abs(rp.BubbleEnd.X) < 0.01)
                {
                    origineX = rp.BubbleEnd.X;
                    plans["Gauche"] = new PlanRef { Nom = "Gauche", Axe = 'X', Mm = 0, PiedExact = 0, Plan = rp };
                }
                if (Math.Abs(rp.Normal.Y) > 0.9 && Math.Abs(rp.BubbleEnd.Y) < 0.01)
                {
                    origineY = rp.BubbleEnd.Y;
                    plans["CentreLargeur"] = new PlanRef { Nom = "CentreLargeur", Axe = 'Y', Mm = 0, PiedExact = 0, Plan = rp };
                }
            }
            if (!plans.ContainsKey("Gauche") || !plans.ContainsKey("CentreLargeur"))
                throw new InvalidOperationException("Plans d'origine du gabarit introuvables.");
        }

        // ------------------------------------------------------------------ paramètres
        FamilyParameter Ajouter(string nom, ForgeTypeId groupe, ForgeTypeId spec, bool instance)
        {
            FamilyParameter p = fm.AddParameter(nom, groupe, spec, instance);
            parametres[nom] = p;
            return p;
        }

        void Longueur(string nom, double mm)
        {
            Ajouter(nom, GroupTypeId.Geometry, SpecTypeId.Length, false);
            if (!double.IsNaN(mm)) fm.Set(parametres[nom], MmPied(mm));
        }

        void Formule(string nom, string formule)
        {
            try
            {
                fm.SetFormula(parametres[nom], formule);
            }
            catch (Exception ex)
            {
                journal.Ligne("formule ECHEC " + nom + " : " + ex.Message);
            }
        }

        double Valeur(FamilyParameter p)
        {
            return fm.CurrentType.AsDouble(p).GetValueOrDefault();
        }

        double LireMm(string nom)
        {
            return PiedMm(Valeur(parametres[nom]));
        }

        void Texte(string nom, string valeur)
        {
            Ajouter(nom, GroupTypeId.IdentityData, SpecTypeId.String.Text, false);
            fm.Set(parametres[nom], valeur);
        }

        void ParametreIntegre(BuiltInParameter bip, string valeur)
        {
            try
            {
                FamilyParameter p = fm.get_Parameter(bip);
                if (p != null) fm.Set(p, valeur);
            }
            catch (Exception ex) { journal.Ligne("intégré " + bip + " : " + ex.Message); }
        }

        void CreerParametres()
        {
            if (fm.CurrentType != null) fm.RenameCurrentType("EEU38672");
            else fm.NewType("EEU38672");

            ParametreIntegre(BuiltInParameter.ALL_MODEL_MANUFACTURER, "TROX");
            ParametreIntegre(BuiltInParameter.ALL_MODEL_MODEL, "TKM50HE-PLUS 222x135");
            ParametreIntegre(BuiltInParameter.ALL_MODEL_DESCRIPTION,
                "Centrale de traitement d'air double prise (reprise + air neuf), soufflage filtré HEPA H13 — plan EEU38672");
            ParametreIntegre(BuiltInParameter.ALL_MODEL_URL, "https://www.trox.fr");
            ParametreIntegre(BuiltInParameter.ALL_MODEL_TYPE_COMMENTS,
                "Plan TROX EEU38672 du 03-07-2026, réf. MA1022177. Reprise par A2 (bout X=0), air neuf par A1 (toiture), " +
                "soufflage par J. Côté accès et raccordements : face Y positive. Inclure les puntales (supports) si nécessaire. " +
                "Panneaux intérieurs scellés au mastic polyuréthane. Extérieur Magnelis, isolation laine minérale.");

            // Dimensions générales, mesurées sur le DWG.
            // Registre entrée/reprise (X=0) et registre sortie/soufflage (X max) — 200 mm hors caisson.
            Longueur("Longueur_Registre_Entree", 60);
            Longueur("Longueur_Registre", 60);
            Longueur("Longueur_M1", 2210.4);
            Longueur("Longueur_M2", 2333.2);
            Longueur("Longueur_M3", 1596.4);
            Longueur("Longueur_Totale", double.NaN);
            Longueur("Largeur", 2550);
            Longueur("Hauteur", 1635);
            Longueur("Hauteur_Chassis", 140);
            Longueur("Epaisseur_Panneau", 50);
            Longueur("Bord_Cadre", 80);

            // Registres de reprise (A2) et de soufflage (J) : section libre 1000 × 840, cadre-bride 38 mm.
            Longueur("Largeur_Ouverture", 800);
            Longueur("Hauteur_Ouverture", 345);
            Longueur("Bord_Bride", 38);
            Longueur("Epaisseur_Bride", 20);
            Longueur("Paroi_Registre", 15);
            Longueur("Retrait_Lame", 12);
            Longueur("Epaisseur_Lame", 20);
            Longueur("Jeu_Lame", 8);
            Longueur("Saillie_Actionneur", 80);
            Longueur("Hauteur_Actionneur", 150);

            // Registre d'air neuf A1 en toiture : section 345 × 700, hauteur 180, brides 421 × 776.
            Longueur("Position_Registre_AN", 150);
            Longueur("Longueur_Registre_AN", 675);
            Longueur("Largeur_Registre_AN", 1800);
            Longueur("Hauteur_Registre_AN", 180);
            Longueur("Position_Reprise_Toit", 150);
            Longueur("Longueur_Reprise_Toit", 675);
            Longueur("Largeur_Reprise_Toit", 1800);
            Longueur("Position_Soufflage_Toit", 5435);
            Longueur("Longueur_Soufflage_Toit", 675);
            Longueur("Largeur_Soufflage_Toit", 1800);
            Longueur("Epaisseur_Bride_AN", 12.7);
            Longueur("Position_Lame_AN", 24);

            // Profilés, portes, hublots, quincaillerie.
            Longueur("Saillie_Profil", 20);
            Longueur("Cadre_Porte", 25);
            Longueur("Jeu_Porte", 20);
            Longueur("Epaisseur_Porte", 12);
            // Quincaillerie : cotes fixes (ne doivent PAS s'étirer avec Largeur_Porte / Hauteur).
            Longueur("Taille_Hublot", 220);
            Longueur("Bord_Hublot", 28);
            Longueur("Saillie_Hublot", 8);
            Longueur("Retrait_Vitre", 4);
            Longueur("Position_Poignee", 140);   // décalage depuis bas/haut de porte
            Longueur("Hauteur_Poignee", 70);     // hauteur boîtier poignée
            Longueur("Largeur_Poignee", 55);     // largeur fixe du boîtier (anti-étirement)
            Longueur("Debord_Poignee", 55);      // alias historique = Largeur_Poignee
            Longueur("Saillie_Poignee", 45);
            Longueur("Saillie_Charniere", 18);
            Longueur("Hauteur_Charniere", 70);
            Longueur("Largeur_Charniere", 40);
            Longueur("Saillie_Marquage", 3);
            Longueur("Largeur_Porte_1", 520);
            Longueur("Largeur_Porte_2", 520);
            Longueur("Largeur_Porte_3", 520);
            Longueur("Largeur_Porte_4", 520);
            Longueur("Position_Porte_1", 428.4);
            Longueur("Position_Porte_2", 1779.2);
            Longueur("Position_Porte_3", 3375.6);
            Longueur("Position_Porte_4", 4726.4);

            // Bâti : lumières de levage noires, une par module.
            Longueur("Position_Levage", 98);
            Longueur("Largeur_Levage", 150);
            Longueur("Bas_Levage", 40);
            Longueur("Hauteur_Levage", 60);

            // Support (puntales), masqué par défaut — hauteur 50 mm (5 cm).
            Longueur("Hauteur_Support", 50);
            Longueur("Largeur_Support", 120);

            // Coffret électrique et sectionneurs (photos).
            Longueur("Largeur_Coffret", 220);
            Longueur("Hauteur_Coffret", 180);
            Longueur("Profondeur_Coffret", 110);
            Longueur("Position_Coffret", 450);
            Longueur("Largeur_Interrupteur", 100);
            Longueur("Hauteur_Interrupteur", 130);
            Longueur("Profondeur_Interrupteur", 90);
            Longueur("Position_Interrupteur", 900);
            Longueur("Ecart_Interrupteur", 10);
            Longueur("Retrait_Bouton", 30);
            Longueur("Saillie_Bouton", 30);

            // Piquages de la batterie froide (2 1/2") et des condensats.
            Longueur("Saillie_Piquage", 67);
            Longueur("Longueur_Raccord", 20);
            Longueur("Position_Piquage", 1819.2);
            Longueur("Hauteur_Piquage_Depart", 1317.2);
            Longueur("Hauteur_Piquage_Retour", 663.2);
            Longueur("Hauteur_Condensats", 336.2);
            Longueur("Cote_Piquage", 70);
            Longueur("Demi_Piquage", double.NaN);
            Ajouter("Diametre_Batterie", GroupTypeId.Plumbing, SpecTypeId.PipeSize, false);
            fm.Set(parametres["Diametre_Batterie"], MmPied(65));
            Ajouter("Diametre_Condensats", GroupTypeId.Plumbing, SpecTypeId.PipeSize, false);
            fm.Set(parametres["Diametre_Condensats"], MmPied(32));
            Ajouter("Rayon_Batterie", GroupTypeId.Plumbing, SpecTypeId.PipeSize, false);
            Ajouter("Rayon_Condensats", GroupTypeId.Plumbing, SpecTypeId.PipeSize, false);

            // Équipements internes (X depuis la face de reprise).
            Longueur("Profondeur_Filtre_B", 350);
            Longueur("Profondeur_Batterie_C", 320);
            Longueur("Profondeur_Separateur", 107);
            Longueur("Profondeur_Batterie_D", 100);
            Longueur("Profondeur_Ventilateur", 400);
            Longueur("Profondeur_HEPA", 292);
            Longueur("Position_Filtre_B", 803);
            Longueur("Position_Batterie_C", 1268);
            Longueur("Position_Separateur", 1608);
            Longueur("Position_Batterie_D", 2512);
            Longueur("Position_Ventilateur", 3400);
            Longueur("Position_HEPA", 4487);
            Longueur("Position_Cloison", 3314);
            Longueur("Position_Cadre_Sortie", 4810);

            // Valeurs calculées (créent les plans ; les égalités tiennent les axes de symétrie).
            Longueur("Demi_Largeur", double.NaN);
            Longueur("Demi_Ouverture_Y", double.NaN);
            Longueur("Decalage_Ouverture", double.NaN);
            Longueur("Pas_Lame", double.NaN);
            Longueur("Demi_Registre_AN_X", double.NaN);
            Longueur("Demi_Registre_AN_Y", double.NaN);
            Longueur("Demi_Hublot", double.NaN);
            Longueur("Demi_Charniere", double.NaN);
            Longueur("Demi_Coffret", double.NaN);
            Longueur("Hauteur_Enveloppe", double.NaN);
            Longueur("Largeur_Interieure", double.NaN);
            Longueur("Tiers_Interieur", double.NaN);
            Formule("Longueur_Totale", "Longueur_M1 + Longueur_M2 + Longueur_M3 + Longueur_Registre_Entree + Longueur_Registre");
            Formule("Demi_Largeur", "Largeur / 2");
            Formule("Demi_Ouverture_Y", "Largeur_Ouverture / 2");
            Formule("Decalage_Ouverture", "(Hauteur - Hauteur_Ouverture) / 2");
            Formule("Pas_Lame", "Hauteur_Ouverture / 5");
            Formule("Demi_Registre_AN_X", "Longueur_Registre_AN / 2");
            Formule("Demi_Registre_AN_Y", "Largeur_Registre_AN / 2");
            Longueur("Demi_Reprise_Toit_Y", double.NaN);
            Longueur("Demi_Soufflage_Toit_Y", double.NaN);
            Formule("Demi_Reprise_Toit_Y", "Largeur_Reprise_Toit / 2");
            Formule("Demi_Soufflage_Toit_Y", "Largeur_Soufflage_Toit / 2");
            Formule("Demi_Piquage", "Cote_Piquage / 2");
            Formule("Demi_Hublot", "Taille_Hublot / 2");
            Formule("Demi_Charniere", "Hauteur_Charniere / 2");
            Formule("Demi_Coffret", "Largeur_Coffret / 2");
            Formule("Hauteur_Enveloppe", "Hauteur + Hauteur_Chassis");
            Formule("Largeur_Interieure", "Largeur - 2 * Epaisseur_Panneau");
            Formule("Tiers_Interieur", "Largeur_Interieure / 3");
            Formule("Rayon_Batterie", "Diametre_Batterie / 2");
            Formule("Rayon_Condensats", "Diametre_Condensats / 2");

            // Visibilité.
            Ajouter("Afficher_Sens_Air", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, false);
            fm.Set(parametres["Afficher_Sens_Air"], 0);
            Ajouter("Afficher_Support", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, false);
            fm.Set(parametres["Afficher_Support"], 0);
            // Extracteurs : 2 portes seulement + pas d'hydraulique.
            Ajouter("Afficher_Porte_3", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, false);
            fm.Set(parametres["Afficher_Porte_3"], 1);
            Ajouter("Afficher_Porte_4", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, false);
            fm.Set(parametres["Afficher_Porte_4"], 1);
            Ajouter("Afficher_Hydraulique", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, false);
            fm.Set(parametres["Afficher_Hydraulique"], 1);
            foreach (string visNom in new[]
            {
                "Afficher_Ouverture_Entree", "Afficher_Joue_Pleine_Entree",
                "Afficher_Ouverture_Sortie", "Afficher_Joue_Pleine_Sortie",
                "Afficher_Entree_Bout", "Afficher_Reprise_Bout", "Afficher_AN_Bout",
                "Afficher_Soufflage_Bout", "Afficher_Reprise_Toit", "Afficher_AN_Toit",
                "Afficher_Soufflage_Toit"
            })
            {
                Ajouter(visNom, GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, false);
                fm.Set(parametres[visNom], visNom.Contains("Toit") || visNom == "Afficher_Joue_Pleine_Entree" || visNom == "Afficher_Joue_Pleine_Sortie" ? 1 : 0);
            }
            // Référence CTA 01 : le DXF dessine un registre de toiture à chaque extrémité.
            fm.Set(parametres["Afficher_Reprise_Toit"], 1);
            fm.Set(parametres["Afficher_AN_Toit"], 1);
            fm.Set(parametres["Afficher_Soufflage_Toit"], 1);
            fm.Set(parametres["Afficher_Joue_Pleine_Entree"], 1);
            fm.Set(parametres["Afficher_Joue_Pleine_Sortie"], 1);
            fm.Set(parametres["Afficher_Ouverture_Entree"], 0);
            fm.Set(parametres["Afficher_Ouverture_Sortie"], 0);
            fm.Set(parametres["Afficher_Entree_Bout"], 0);
            fm.Set(parametres["Afficher_Soufflage_Bout"], 0);
            // Un seul volume de toiture à l'entrée : si l'air neuf occupe déjà ce registre,
            // le solide de reprise superposé reste masqué. Les connecteurs restent distincts.
            Ajouter("Afficher_Toit_Reprise_Solide", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, false);
            Formule("Afficher_Toit_Reprise_Solide", "and(Afficher_Reprise_Toit, not(Afficher_AN_Toit))");
            Ajouter("Afficher_Conn_Reprise_Toit_Commun", GroupTypeId.Visibility, SpecTypeId.Boolean.YesNo, false);
            Formule("Afficher_Conn_Reprise_Toit_Commun", "and(Afficher_Reprise_Toit, Afficher_AN_Toit)");

            // Données MEP. Débits et pertes de charge absents du plan : 0 à renseigner.
            Ajouter("Débit_Soufflage", GroupTypeId.MechanicalAirflow, SpecTypeId.AirFlow, false);
            Ajouter("Débit_Reprise", GroupTypeId.MechanicalAirflow, SpecTypeId.AirFlow, false);
            Ajouter("Débit_Air_Neuf", GroupTypeId.MechanicalAirflow, SpecTypeId.AirFlow, false);
            Ajouter("Perte_Charge", GroupTypeId.MechanicalAirflow, SpecTypeId.HvacPressure, false);
            foreach (string n in new[] { "Débit_Soufflage", "Débit_Reprise", "Débit_Air_Neuf", "Perte_Charge" })
                fm.Set(parametres[n], 0.0);
            Ajouter("Débit_Eau_Glacée", GroupTypeId.Plumbing, SpecTypeId.Flow, false);
            fm.Set(parametres["Débit_Eau_Glacée"], 0.0);
            Ajouter("Puissance_Electrique", GroupTypeId.Electrical, SpecTypeId.HvacPower, false);
            fm.Set(parametres["Puissance_Electrique"], UnitUtils.ConvertToInternalUnits(60.6, UnitTypeId.Kilowatts));
            Ajouter("Puissance_Apparente", GroupTypeId.Electrical, SpecTypeId.ApparentPower, false);
            fm.Set(parametres["Puissance_Apparente"], UnitUtils.ConvertToInternalUnits(60600, UnitTypeId.VoltAmperes));
            Ajouter("Tension", GroupTypeId.Electrical, SpecTypeId.ElectricalPotential, false);
            fm.Set(parametres["Tension"], UnitUtils.ConvertToInternalUnits(400, UnitTypeId.Volts));
            Ajouter("Masse", GroupTypeId.Data, SpecTypeId.Mass, false);
            fm.Set(parametres["Masse"], 0.0);

            Ajouter("Repère", GroupTypeId.IdentityData, SpecTypeId.String.Text, true);
            fm.Set(parametres["Repère"], "");
            Texte("Plan_Fabricant", "EEU38672 — réf. MA1022177 — 03-07-2026");
            Texte("Niveau_Developpement", "LOD 400");
            Texte("Registres", "A2 reprise JZ-S-R/(Z40) 1000×840 — A1 air neuf JZ-S-R/(Z40) 345×700 en toiture — J soufflage JZ-LL/(Z40) 1000×840");
            Texte("Filtre_B", "ZL Coarse 90% 6×592×592×47 + 2×287×592×47 ; PFN ePM1 90% 6×592×592×350 + 2×287×592×350");
            Texte("Batterie_C", "TWCT40D Cu-Al 7 rangs 30 tubes, ailettes 1900 mm, 2 passes, eau glacée, raccords 2 1/2\"");
            Texte("Batterie_D", "TEC 1025×680×100, 45 kW, 5 étages, électrique");
            Texte("Ventilateur_F", "3 × GR40I-ZID.GG.CR 116898/A01, moteurs 3 × 5,2 kW (AP00001C)");
            Texte("Filtre_H", "MFC-H13 : 3 × 610×610×292 + 3 × 305×610×292");
            Texte("Finition", "Panneaux et portes RAL 9010, bâti anthracite, poignées et charnières TROX ; connecteur condensats sans siphon ; puntales 50 mm");
        }

        // ------------------------------------------------------------------ plans de référence
        PlanRef Nouveau(string nom, char axe, double pied)
        {
            XYZ bulle, libre, troisieme;
            if (axe == 'X')
            {
                double x = origineX + pied;
                bulle = new XYZ(x, origineY - 8, 0);
                libre = new XYZ(x, origineY + 8, 0);
                troisieme = new XYZ(x, origineY - 8, 2);
            }
            else if (axe == 'Y')
            {
                double y = origineY + pied;
                bulle = new XYZ(origineX - 8, y, 0);
                libre = new XYZ(origineX + 8, y, 0);
                troisieme = new XYZ(origineX - 8, y, 2);
            }
            else
            {
                bulle = new XYZ(origineX - 8, origineY, pied);
                libre = new XYZ(origineX + 8, origineY, pied);
                troisieme = new XYZ(origineX - 8, origineY + 2, pied);
            }
            View vue = axe == 'Z' ? vueFace : vuePlan;
            ReferencePlane rp = doc.FamilyCreate.NewReferencePlane2(bulle, libre, troisieme, vue);
            rp.Name = nom;
            PlanRef plan = new PlanRef { Nom = nom, Axe = axe, Mm = PiedMm(pied), PiedExact = pied, Plan = rp };
            plans[nom] = plan;
            return plan;
        }

        double PiedParam(string nom)
        {
            return Valeur(parametres[nom]);
        }

        // Plan décalé d'un paramètre, sans cote (la position est tenue par une égalité).
        PlanRef Libre(string nom, PlanRef depuis, string parametre, double facteur)
        {
            return Nouveau(nom, depuis.Axe, depuis.PiedExact + facteur * PiedParam(parametre));
        }

        // Plan décalé d'un paramètre, avec la cote étiquetée.
        PlanRef N(string nom, PlanRef depuis, string parametre, int signe)
        {
            PlanRef p = Libre(nom, depuis, parametre, signe);
            if (signe > 0) Etiqueter(depuis, p, parametre);
            else Etiqueter(p, depuis, parametre);
            return p;
        }

        // Axe médian tenu par une cote d'égalité.
        PlanRef Milieu(string nom, PlanRef a, PlanRef b)
        {
            PlanRef m = Nouveau(nom, a.Axe, (a.PiedExact + b.PiedExact) / 2);
            Egaliser(new[] { a, m, b });
            return m;
        }

        // Paire symétrique autour d'un axe, cote d'ensemble étiquetée.
        PlanRef[] Symetrique(string nom, PlanRef axe, string demi, string total)
        {
            PlanRef a = Libre(nom + "_neg", axe, demi, -1);
            PlanRef b = Libre(nom + "_pos", axe, demi, 1);
            Egaliser(new[] { a, axe, b });
            Etiqueter(a, b, total);
            return new[] { a, b };
        }

        // GetReference() n'est pas une référence géométrique. La cote et l'alignement
        // veulent la ligne du plan telle qu'elle est dessinée dans la vue.
        Reference RefGeom(PlanRef plan, View vue)
        {
            Options opt = new Options();
            opt.ComputeReferences = true;
            opt.IncludeNonVisibleObjects = true;
            opt.View = vue;
            GeometryElement ge = plan.Plan.get_Geometry(opt);
            if (ge != null)
            {
                foreach (GeometryObject go in ge)
                {
                    Curve c = go as Curve;
                    if (c != null && c.Reference != null) return c.Reference;
                }
            }
            return plan.Plan.GetReference();
        }

        Line LigneCote(PlanRef a, PlanRef b)
        {
            int i = a.Axe == 'X' ? 0 : a.Axe == 'Y' ? 1 : 2;
            double dec = -MmPied(2000 + 120 * compteurCotes[i]++);
            if (a.Axe == 'Z')
                return Line.CreateBound(new XYZ(origineX + dec, origineY, a.Pied), new XYZ(origineX + dec, origineY, b.Pied));
            if (a.Axe == 'Y')
                return Line.CreateBound(new XYZ(origineX + dec, origineY + a.Pied, 0), new XYZ(origineX + dec, origineY + b.Pied, 0));
            return Line.CreateBound(new XYZ(origineX + a.Pied, origineY + dec, 0), new XYZ(origineX + b.Pied, origineY + dec, 0));
        }

        void Etiqueter(PlanRef a, PlanRef b, string parametre)
        {
            try
            {
                doc.Regenerate();
                View vue = a.Axe == 'Z' ? vueFace : vuePlan;
                ReferenceArray refs = new ReferenceArray();
                refs.Append(RefGeom(a, vue));
                refs.Append(RefGeom(b, vue));
                Dimension cote = doc.FamilyCreate.NewDimension(vue, LigneCote(a, b), refs);
                cote.FamilyLabel = parametres[parametre];
            }
            catch (Exception ex)
            {
                journal.Ligne("cote ECHEC " + a.Nom + " → " + b.Nom + " (" + parametre + ") : " + ex.Message);
            }
        }

        void Egaliser(PlanRef[] liste)
        {
            try
            {
                doc.Regenerate();
                View vue = liste[0].Axe == 'Z' ? vueFace : vuePlan;
                ReferenceArray refs = new ReferenceArray();
                foreach (PlanRef p in liste) refs.Append(RefGeom(p, vue));
                Dimension cote = doc.FamilyCreate.NewDimension(vue, LigneCote(liste[0], liste[liste.Length - 1]), refs);
                cote.AreSegmentsEqual = true;
            }
            catch (Exception ex)
            {
                journal.Ligne("egalite ECHEC " + liste[0].Nom + " : " + ex.Message);
            }
        }

        void CreerPlans()
        {
            PlanRef g = plans["Gauche"];
            PlanRef c = plans["CentreLargeur"];
            const string EP = "Epaisseur_Panneau";

            // --- X : chaîne reprise → modules → soufflage.
            PlanRef corpsG = N("Corps_Gauche", g, "Longueur_Registre_Entree", 1);
            PlanRef j1 = N("Jonction_M1", corpsG, "Longueur_M1", 1);
            PlanRef j2 = N("Jonction_M2", j1, "Longueur_M2", 1);
            PlanRef corpsD = N("Corps_Droite", j2, "Longueur_M3", 1);
            PlanRef d = N("Droite", corpsD, "Longueur_Registre", 1);
            N("Peau_Gauche", corpsG, EP, 1);
            N("Peau_Droite", corpsD, EP, -1);
            N("Cadre_M1_Gauche", j1, EP, -1);
            N("Cadre_M1_Droite", j1, EP, 1);
            N("Cadre_M2_Gauche", j2, EP, -1);
            N("Cadre_M2_Droite", j2, EP, 1);
            PlanRef cloison = N("Cloison", g, "Position_Cloison", 1);
            N("Cloison_Droite", cloison, EP, 1);
            PlanRef cs = N("Cadre_Sortie", g, "Position_Cadre_Sortie", 1);
            N("Cadre_Sortie_Gauche", cs, EP, -1);
            N("Cadre_Sortie_Droite", cs, EP, 1);

            // Registres d'extrémité : bride extérieure, caisson, bride côté corps, lames.
            N("Bride_Reprise_Ext", g, "Epaisseur_Bride", 1);
            N("Bride_Reprise_Int", corpsG, "Epaisseur_Bride", -1);
            N("Bride_Soufflage_Int", corpsD, "Epaisseur_Bride", 1);
            N("Bride_Soufflage_Ext", d, "Epaisseur_Bride", -1);
            PlanRef la0 = N("Lame_Reprise_X0", g, "Retrait_Lame", 1);
            N("Lame_Reprise_X1", la0, "Epaisseur_Lame", 1);
            PlanRef ls0 = N("Lame_Soufflage_X0", corpsD, "Retrait_Lame", 1);
            N("Lame_Soufflage_X1", ls0, "Epaisseur_Lame", 1);

            // Registre d'air neuf A1.
            PlanRef an0 = N("AN_X0", g, "Position_Registre_AN", 1);
            PlanRef an1 = N("AN_X1", an0, "Longueur_Registre_AN", 1);
            Milieu("AN_Xm", an0, an1);
            N("AN_Paroi_X0", an0, "Paroi_Registre", -1);
            N("AN_Paroi_X1", an1, "Paroi_Registre", 1);
            N("AN_Bride_X0", an0, "Bord_Bride", -1);
            N("AN_Bride_X1", an1, "Bord_Bride", 1);

            PlanRef rp0 = N("RP_X0", g, "Position_Reprise_Toit", 1);
            PlanRef rp1 = N("RP_X1", rp0, "Longueur_Reprise_Toit", 1);
            N("RP_Paroi_X0", rp0, "Paroi_Registre", -1);
            N("RP_Paroi_X1", rp1, "Paroi_Registre", 1);
            N("RP_Bride_X0", rp0, "Bord_Bride", -1);
            N("RP_Bride_X1", rp1, "Bord_Bride", 1);

            PlanRef sf0 = N("SF_X0", g, "Position_Soufflage_Toit", 1);
            PlanRef sf1 = N("SF_X1", sf0, "Longueur_Soufflage_Toit", 1);
            N("SF_Paroi_X0", sf0, "Paroi_Registre", -1);
            N("SF_Paroi_X1", sf1, "Paroi_Registre", 1);
            N("SF_Bride_X0", sf0, "Bord_Bride", -1);
            N("SF_Bride_X1", sf1, "Bord_Bride", 1);

            PlanRef pq = N("Piquage_Xm", g, "Position_Piquage", 1);
            Symetrique("Piquage_X", pq, "Demi_Piquage", "Cote_Piquage");
            plans["Piquage_X0"] = plans["Piquage_X_neg"];
            plans["Piquage_X1"] = plans["Piquage_X_pos"];

            // Portes : vantail, jambages, poignées, hublot.
            for (int n = 1; n <= 4; n++)
            {
                string p = "Porte" + n;
                PlanRef x0 = N(p + "_X0", g, "Position_Porte_" + n, 1);
                PlanRef x1 = N(p + "_X1", x0, "Largeur_Porte_" + n, 1);
                N(p + "_Jambage_X0", x0, "Cadre_Porte", -1);
                N(p + "_Jambage_X1", x1, "Cadre_Porte", 1);
                // Poignée : largeur fixe depuis le montant côté ouverture (anti-déformation).
                N(p + "_Poignee_X0", x1, "Largeur_Poignee", -1);
                // Charnière : largeur fixe depuis le montant côté pivot.
                N(p + "_Charniere_X1", x0, "Largeur_Charniere", 1);
                PlanRef m = Milieu(p + "_Xm", x0, x1);
                PlanRef[] h = Symetrique(p + "_Hublot_X", m, "Demi_Hublot", "Taille_Hublot");
                N(p + "_Vitre_X0", h[0], "Bord_Hublot", 1);
                N(p + "_Vitre_X1", h[1], "Bord_Hublot", -1);
            }

            // Coffret et sectionneurs, centrés dans le panneau fixe entre les portes 2 et 3.
            PlanRef cm = Milieu("Coffret_Xm", plans["Porte2_X1"], plans["Porte3_X0"]);
            Symetrique("Coffret_X", cm, "Demi_Coffret", "Largeur_Coffret");
            PlanRef i1b = N("Inter1_X1", cm, "Ecart_Interrupteur", -1);
            PlanRef i1a = N("Inter1_X0", i1b, "Largeur_Interrupteur", -1);
            PlanRef i2a = N("Inter2_X0", cm, "Ecart_Interrupteur", 1);
            PlanRef i2b = N("Inter2_X1", i2a, "Largeur_Interrupteur", 1);
            N("Bouton1_X0", i1a, "Retrait_Bouton", 1);
            N("Bouton1_X1", i1b, "Retrait_Bouton", -1);
            N("Bouton2_X0", i2a, "Retrait_Bouton", 1);
            N("Bouton2_X1", i2b, "Retrait_Bouton", -1);

            // Lumières de levage du bâti, une par module.
            PlanRef[] debuts = { corpsG, j1, j2 };
            for (int k = 0; k < 3; k++)
            {
                PlanRef l0 = N("Levage" + k + "_X0", debuts[k], "Position_Levage", 1);
                N("Levage" + k + "_X1", l0, "Largeur_Levage", 1);
            }
            N("Support_Traverse_G", corpsG, "Largeur_Support", 1);
            N("Support_Traverse_D", corpsD, "Largeur_Support", -1);

            EquipementX("Filtre", "Position_Filtre_B", "Profondeur_Filtre_B");
            EquipementX("BatterieC", "Position_Batterie_C", "Profondeur_Batterie_C");
            EquipementX("Separateur", "Position_Separateur", "Profondeur_Separateur");
            EquipementX("BatterieD", "Position_Batterie_D", "Profondeur_Batterie_D");
            EquipementX("Ventilateur", "Position_Ventilateur", "Profondeur_Ventilateur");
            EquipementX("HEPA", "Position_HEPA", "Profondeur_HEPA");

            // --- Y : largeur symétrique, côté accès en Y positif.
            PlanRef[] faces = Symetrique("Face", c, "Demi_Largeur", "Largeur");
            PlanRef av = faces[0];
            PlanRef ar = faces[1];
            av.Plan.Name = "Avant"; av.Nom = "Avant"; plans["Avant"] = av;
            ar.Plan.Name = "Arriere_Acces"; ar.Nom = "Arriere"; plans["Arriere"] = ar;
            PlanRef peauAv = N("Peau_Avant", av, EP, 1);
            PlanRef peauAr = N("Peau_Arriere", ar, EP, -1);
            PlanRef extProfil = N("Ext_Profil", ar, "Saillie_Profil", 1);
            N("Ext_Profil_Avant", av, "Saillie_Profil", -1);
            PlanRef extPorte = N("Ext_Porte", ar, "Epaisseur_Porte", 1);
            N("Ext_Vitre", extPorte, "Retrait_Vitre", -1);
            N("Ext_Hublot", extPorte, "Saillie_Hublot", 1);
            N("Ext_Poignee", extProfil, "Saillie_Poignee", 1);
            N("Ext_Charniere", extProfil, "Saillie_Charniere", 1);
            N("Ext_Marquage", ar, "Saillie_Marquage", 1);
            N("Ext_Marquage_Avant", av, "Saillie_Marquage", -1);
            N("Ext_Coffret", ar, "Profondeur_Coffret", 1);
            PlanRef extInter = N("Ext_Interrupteur", ar, "Profondeur_Interrupteur", 1);
            N("Ext_Bouton", extInter, "Saillie_Bouton", 1);
            PlanRef extPiq = N("Ext_Piquage", ar, "Saillie_Piquage", 1);
            N("Raccord_Piquage", extPiq, "Longueur_Raccord", -1);
            N("Support_Avant", av, "Largeur_Support", 1);
            N("Support_Arriere", ar, "Largeur_Support", -1);

            PlanRef[] ouvY = Symetrique("Ouverture_Y", c, "Demi_Ouverture_Y", "Largeur_Ouverture");
            N("Paroi_Y_neg", ouvY[0], "Paroi_Registre", -1);
            PlanRef paroiYp = N("Paroi_Y_pos", ouvY[1], "Paroi_Registre", 1);
            N("Bride_Y_neg", ouvY[0], "Bord_Bride", -1);
            N("Bride_Y_pos", ouvY[1], "Bord_Bride", 1);
            N("Actionneur_Y", paroiYp, "Saillie_Actionneur", 1);

            N("Trou_Y_neg", peauAv, "Bord_Cadre", 1);
            N("Trou_Y_pos", peauAr, "Bord_Cadre", -1);
            PlanRef v1 = Libre("Vent_Y1", peauAv, "Tiers_Interieur", 1);
            PlanRef v2 = Libre("Vent_Y2", v1, "Tiers_Interieur", 1);
            Egaliser(new[] { peauAv, v1, v2, peauAr });

            PlanRef[] anY = Symetrique("AN_Y", c, "Demi_Registre_AN_Y", "Largeur_Registre_AN");
            N("AN_Paroi_Y_neg", anY[0], "Paroi_Registre", -1);
            PlanRef anParoiYp = N("AN_Paroi_Y_pos", anY[1], "Paroi_Registre", 1);
            N("AN_Bride_Y_neg", anY[0], "Bord_Bride", -1);
            N("AN_Bride_Y_pos", anY[1], "Bord_Bride", 1);
            N("AN_Actionneur_Y", anParoiYp, "Saillie_Actionneur", 1);
            N("AN_Marquage_Y", anParoiYp, "Saillie_Marquage", 1);

            PlanRef[] rpY = Symetrique("RP_Y", c, "Demi_Reprise_Toit_Y", "Largeur_Reprise_Toit");
            N("RP_Paroi_Y_neg", rpY[0], "Paroi_Registre", -1);
            N("RP_Paroi_Y_pos", rpY[1], "Paroi_Registre", 1);
            N("RP_Bride_Y_neg", rpY[0], "Bord_Bride", -1);
            N("RP_Bride_Y_pos", rpY[1], "Bord_Bride", 1);

            PlanRef[] sfY = Symetrique("SF_Y", c, "Demi_Soufflage_Toit_Y", "Largeur_Soufflage_Toit");
            N("SF_Paroi_Y_neg", sfY[0], "Paroi_Registre", -1);
            N("SF_Paroi_Y_pos", sfY[1], "Paroi_Registre", 1);
            N("SF_Bride_Y_neg", sfY[0], "Bord_Bride", -1);
            N("SF_Bride_Y_pos", sfY[1], "Bord_Bride", 1);

            // --- Z.
            PlanRef dessous = Nouveau("Dessous", 'Z', 0);
            PlanRef hc = N("Haut_Chassis", dessous, "Hauteur_Chassis", 1);
            PlanRef hb = N("Haut_Corps", hc, "Hauteur", 1);
            PlanRef mi = Milieu("Mi_Corps", hc, hb);
            PlanRef peauBas = N("Peau_Bas", hc, EP, 1);
            PlanRef peauHaut = N("Peau_Haut", hb, EP, -1);
            N("Trou_Z_bas", peauBas, "Bord_Cadre", 1);
            N("Trou_Z_haut", peauHaut, "Bord_Cadre", -1);

            PlanRef ouvZb = Libre("Ouverture_Z_bas", hc, "Decalage_Ouverture", 1);
            PlanRef ouvZh = N("Ouverture_Z_haut", ouvZb, "Hauteur_Ouverture", 1);
            Egaliser(new[] { ouvZb, mi, ouvZh });
            N("Paroi_Z_bas", ouvZb, "Paroi_Registre", -1);
            N("Paroi_Z_haut", ouvZh, "Paroi_Registre", 1);
            N("Bride_Z_bas", ouvZb, "Bord_Bride", -1);
            N("Bride_Z_haut", ouvZh, "Bord_Bride", 1);
            N("Actionneur_Z", ouvZb, "Hauteur_Actionneur", 1);

            // Cinq lames de 168 mm (pas égal), jeu en bas de chaque lame.
            PlanRef[] pas = new PlanRef[6];
            pas[0] = ouvZb;
            for (int k = 1; k < 5; k++) pas[k] = Libre("Lame_Pas_" + k, ouvZb, "Pas_Lame", k);
            pas[5] = ouvZh;
            Egaliser(pas);
            for (int k = 0; k < 5; k++) N("Lame_Bas_" + k, pas[k], "Jeu_Lame", 1);

            PlanRef porteBas = N("Porte_Bas", hc, "Jeu_Porte", 1);
            PlanRef porteHaut = N("Porte_Haut", hb, "Jeu_Porte", -1);
            PlanRef pb0 = N("Poignee_Bas_Z0", porteBas, "Position_Poignee", 1);
            N("Poignee_Bas_Z1", pb0, "Hauteur_Poignee", 1);
            PlanRef ph1 = N("Poignee_Haut_Z1", porteHaut, "Position_Poignee", -1);
            N("Poignee_Haut_Z0", ph1, "Hauteur_Poignee", -1);
            // Charnière milieu centrée verticalement sur la porte.
            PlanRef charM = Milieu("Charniere_Milieu_Z", porteBas, porteHaut);
            Symetrique("Charniere_Milieu_Z", charM, "Demi_Charniere", "Hauteur_Charniere");
            // Alias Z0/Z1 pour la géométrie.
            plans["Charniere_Milieu_Z0"] = plans["Charniere_Milieu_Z_neg"];
            plans["Charniere_Milieu_Z1"] = plans["Charniere_Milieu_Z_pos"];
            // Hublot centré horizontalement (déjà via Xm) ET verticalement sur la porte.
            PlanRef hublotM = Milieu("Hublot_Zm", porteBas, porteHaut);
            Symetrique("Hublot_Z", hublotM, "Demi_Hublot", "Taille_Hublot");
            plans["Hublot_Z0"] = plans["Hublot_Z_neg"];
            plans["Hublot_Z1"] = plans["Hublot_Z_pos"];
            N("Vitre_Z0", plans["Hublot_Z0"], "Bord_Hublot", 1);
            N("Vitre_Z1", plans["Hublot_Z1"], "Bord_Hublot", -1);

            PlanRef anB = N("AN_Bride_Bas", hb, "Epaisseur_Bride_AN", 1);
            PlanRef anH = N("AN_Haut", hb, "Hauteur_Registre_AN", 1);
            PlanRef anBh = N("AN_Bride_Haut", anH, "Epaisseur_Bride_AN", -1);
            PlanRef anL0 = N("AN_Lame_Z0", hb, "Position_Lame_AN", 1);
            N("AN_Lame_Z1", anL0, "Epaisseur_Lame", 1);
            N("Ext_Toit", hb, "Saillie_Marquage", 1);

            PlanRef cz0 = N("Coffret_Z0", hc, "Position_Coffret", 1);
            N("Coffret_Z1", cz0, "Hauteur_Coffret", 1);
            PlanRef iz0 = N("Inter_Z0", hc, "Position_Interrupteur", 1);
            PlanRef iz1 = N("Inter_Z1", iz0, "Hauteur_Interrupteur", 1);
            N("Bouton_Z0", iz0, "Retrait_Bouton", 1);
            N("Bouton_Z1", iz1, "Retrait_Bouton", -1);

            PlanRef lz0 = N("Levage_Z0", dessous, "Bas_Levage", 1);
            N("Levage_Z1", lz0, "Hauteur_Levage", 1);
            N("Support_Bas", dessous, "Hauteur_Support", -1);

            PlanRef zd = N("Piquage_Dep_Zm", dessous, "Hauteur_Piquage_Depart", 1);
            Symetrique("Piquage_Dep_Z", zd, "Demi_Piquage", "Cote_Piquage");
            plans["Piquage_Dep_Z0"] = plans["Piquage_Dep_Z_neg"];
            plans["Piquage_Dep_Z1"] = plans["Piquage_Dep_Z_pos"];
            PlanRef zr = N("Piquage_Ret_Zm", dessous, "Hauteur_Piquage_Retour", 1);
            Symetrique("Piquage_Ret_Z", zr, "Demi_Piquage", "Cote_Piquage");
            plans["Piquage_Ret_Z0"] = plans["Piquage_Ret_Z_neg"];
            plans["Piquage_Ret_Z1"] = plans["Piquage_Ret_Z_pos"];
            PlanRef zc = N("Piquage_Cond_Zm", dessous, "Hauteur_Condensats", 1);
            Symetrique("Piquage_Cond_Z", zc, "Demi_Piquage", "Cote_Piquage");
            plans["Piquage_Cond_Z0"] = plans["Piquage_Cond_Z_neg"];
            plans["Piquage_Cond_Z1"] = plans["Piquage_Cond_Z_pos"];

            Marquer(plans["Droite"], 5);
            Marquer(plans["Avant"], 6);
            Marquer(plans["Arriere"], 8);
            Marquer(dessous, 9);
            Marquer(hb, 11);
            journal.Ligne("plans " + plans.Count + "  cotes X/Y/Z " + compteurCotes[0] + "/" + compteurCotes[1] + "/" + compteurCotes[2]);
        }

        void EquipementX(string prefixe, string position, string profondeur)
        {
            PlanRef a = N(prefixe + "_X0", plans["Gauche"], position, 1);
            N(prefixe + "_X1", a, profondeur, 1);
        }

        // Code « Is Reference » du gabarit anglais : 5 Right, 6 Front, 8 Back, 9 Bottom, 11 Top.
        void Marquer(PlanRef plan, int code)
        {
            foreach (Parameter p in plan.Plan.Parameters)
            {
                if (p.Definition.Name == "Is Reference" && !p.IsReadOnly)
                {
                    p.Set(code);
                    return;
                }
            }
        }

        // ------------------------------------------------------------------ matières et sous-catégories
        ElementId Matiere(string nom, byte r, byte g, byte b, int transparence)
        {
            Material m = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
                .FirstOrDefault(x => x.Name == nom);
            if (m == null) m = doc.GetElement(Material.Create(doc, nom)) as Material;
            m.Color = new Color(r, g, b);
            m.Shininess = 40;
            m.Smoothness = 50;
            m.Transparency = transparence;
            return m.Id;
        }

        void Mat(string cle, string parametre, string nom, byte r, byte g, byte b, int transparence)
        {
            ElementId id = Matiere(nom, r, g, b, transparence);
            FamilyParameter mp = fm.AddParameter(parametre, GroupTypeId.Materials, SpecTypeId.Reference.Material, false);
            fm.Set(mp, id);
            materiaux[cle] = mp;
        }

        void SousCat(string cle, string nom, byte r, byte g, byte b)
        {
            Category sc = doc.Settings.Categories.NewSubcategory(doc.OwnerFamily.FamilyCategory, nom);
            sc.LineColor = new Color(r, g, b);
            sousCats[cle] = sc;
        }

        void CreerSousCategories()
        {
            // Teintes relevées sur les photos de l'unité (panneaux blancs, bâti et profilés anthracite).
            Mat("panneau", "Matériau_Panneaux", "TROX Panneau RAL 9010", 245, 245, 240, 0);
            Mat("profil", "Matériau_Profilés", "TROX Profilé anthracite", 58, 62, 66, 0);
            Mat("porte", "Matériau_Portes", "TROX Porte RAL 9010", 245, 245, 240, 0);
            Mat("bati", "Matériau_Bâti", "TROX Bâti anthracite", 52, 56, 60, 0);
            Mat("noir", "Matériau_Quincaillerie", "TROX Polyamide noir", 22, 22, 24, 0);
            Mat("vitrage", "Matériau_Hublots", "TROX Hublot vitrage fumé", 40, 48, 55, 50);
            Mat("galva", "Matériau_Registres", "Acier galvanisé", 183, 187, 191, 0);
            Mat("actionneur", "Matériau_Actionneurs", "Actionneur gris RAL 7035", 205, 205, 200, 0);
            Mat("tube", "Matériau_Raccords", "Acier tube galvanisé", 160, 163, 166, 0);
            Mat("coffret", "Matériau_Coffret", "Coffret RAL 7035", 205, 207, 204, 0);
            Mat("rouge", "Matériau_Sectionneurs", "Sectionneur rouge", 200, 30, 35, 0);
            Mat("support", "Matériau_Support", "Support acier RAL 7016", 62, 70, 78, 0);
            Mat("chemin", "Matériau_Chemin_Cables", "Chemin de câbles galvanisé", 170, 174, 178, 0);
            Mat("trox", "Matériau_Logo_TROX", "TROX bleu #00458C", 0, 69, 140, 0);
            Mat("badge", "Matériau_Badge_Logo", "Badge logo blanc", 248, 248, 248, 0);
            Mat("interne", "Matériau_Equipements", "TROX Équipement interne", 176, 190, 204, 0);
            Mat("reprise", "Matériau_Fleche_Reprise", "Flux reprise jaune", 230, 160, 0, 0);
            Mat("neuf", "Matériau_Fleche_Air_Neuf", "Flux air neuf vert", 0, 150, 70, 0);
            Mat("soufflage", "Matériau_Fleche_Soufflage", "Flux soufflage bleu", 0, 95, 200, 0);
            Mat("marquage", "Matériau_Marquage", "Marquage gris foncé", 40, 40, 40, 0);

            SousCat("panneaux", "Panneaux", 120, 120, 115);
            SousCat("profils", "Profilés", 40, 44, 48);
            SousCat("portes", "Portes", 110, 110, 105);
            SousCat("hublots", "Hublots", 30, 30, 30);
            SousCat("quincaillerie", "Poignées et charnières", 20, 20, 20);
            SousCat("chassis", "Châssis", 60, 60, 60);
            SousCat("support", "Support (puntales)", 60, 70, 90);
            SousCat("registres", "Registres", 90, 92, 96);
            SousCat("raccords", "Raccordements", 80, 82, 86);
            SousCat("chemin", "Chemin de câbles", 120, 120, 120);
            SousCat("logo", "Logo TROX", 0, 69, 140);
            SousCat("elec", "Équipements électriques", 90, 90, 90);
            SousCat("internes", "Équipements internes", 80, 100, 120);
            SousCat("sens", "Sens d'air", 0, 110, 60);
            SousCat("traits", "Traits fabricant", 20, 20, 20);
        }

        // ------------------------------------------------------------------ géométrie
        XYZ P(double xMm, double yMm, double zMm)
        {
            return new XYZ(origineX + MmPied(xMm), origineY + MmPied(yMm), MmPied(zMm));
        }

        static CurveArray Polygone(IList<XYZ> pts)
        {
            CurveArray ca = new CurveArray();
            for (int i = 0; i < pts.Count; i++)
                ca.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
            return ca;
        }

        CurveArray RectXY(double x0, double x1, double y0, double y1, double z)
        {
            return Polygone(new[] { P(x0, y0, z), P(x1, y0, z), P(x1, y1, z), P(x0, y1, z) });
        }

        CurveArray RectYZ(double x, double y0, double y1, double z0, double z1)
        {
            return Polygone(new[] { P(x, y0, z0), P(x, y1, z0), P(x, y1, z1), P(x, y0, z1) });
        }

        CurveArray RectXZ(double y, double x0, double x1, double z0, double z1)
        {
            return Polygone(new[] { P(x0, y, z0), P(x1, y, z0), P(x1, y, z1), P(x0, y, z1) });
        }

        Extrusion Extruder(CurveArrArray profil, XYZ origine, XYZ normal, double longueurPied)
        {
            SketchPlane esquisse = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(normal, origine));
            try
            {
                return doc.FamilyCreate.NewExtrusion(true, profil, esquisse, longueurPied);
            }
            catch
            {
                CurveArrArray inverse = new CurveArrArray();
                foreach (CurveArray boucle in profil)
                {
                    CurveArray r = new CurveArray();
                    for (int i = boucle.Size - 1; i >= 0; i--)
                        r.Append(boucle.get_Item(i).CreateReversed());
                    inverse.Append(r);
                }
                return doc.FamilyCreate.NewExtrusion(true, inverse, esquisse, longueurPied);
            }
        }

        // vis : 'T' tous niveaux de détail, 'M' moyen et fin, 'F' fin seulement.
        void Habiller(Extrusion e, string nom, string sousCat, string mat, char vis, IEnumerable<PlanRef> cibles)
        {
            if (e == null) return;
            solides.Add(new Solide { Nom = nom, E = e, Cibles = cibles.ToList() });
            nommes[nom] = e;
            try { e.Subcategory = sousCats[sousCat]; } catch (Exception ex) { journal.Ligne("souscat " + nom + " " + ex.Message); }
            try
            {
                fm.AssociateElementParameterToFamilyParameter(e.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), materiaux[mat]);
            }
            catch (Exception ex) { journal.Ligne("matière " + nom + " " + ex.Message); }
            FamilyElementVisibility v = new FamilyElementVisibility(FamilyElementVisibilityType.Model);
            v.IsShownInCoarse = vis == 'T';
            v.IsShownInMedium = vis != 'F';
            v.IsShownInFine = true;
            e.SetVisibility(v);
        }

        PlanRef[] Pl(params string[] noms)
        {
            return noms.Select(n =>
            {
                PlanRef p;
                if (!plans.TryGetValue(n, out p)) throw new KeyNotFoundException("plan " + n);
                return p;
            }).ToArray();
        }

        Extrusion Boite(string nom, string sousCat, string mat, char vis,
            string x0, string x1, string y0, string y1, string z0, string z1)
        {
            try
            {
                PlanRef[] p = Pl(x0, x1, y0, y1, z0, z1);
                Extrusion ext = Extruder(Un(RectXY(p[0].Mm, p[1].Mm, p[2].Mm, p[3].Mm, p[4].Mm)),
                    P(p[0].Mm, p[2].Mm, p[4].Mm), XYZ.BasisZ, MmPied(p[5].Mm - p[4].Mm));
                Habiller(ext, nom, sousCat, mat, vis, p);
                return ext;
            }
            catch (Exception ex)
            {
                journal.Ligne("boîte ECHEC " + nom + " : " + ex.Message);
                return null;
            }
        }

        // Boîte libre (détail photo) : suit les cotes nominales, sans contrainte paramétrique.
        Extrusion BoiteLibre(string nom, string sousCat, string mat, char vis,
            double x0, double x1, double y0, double y1, double z0, double z1)
        {
            try
            {
                if (x1 < x0) { double t = x0; x0 = x1; x1 = t; }
                if (y1 < y0) { double t = y0; y0 = y1; y1 = t; }
                if (z1 < z0) { double t = z0; z0 = z1; z1 = t; }
                Extrusion ext = Extruder(Un(RectXY(x0, x1, y0, y1, z0)), P(x0, y0, z0), XYZ.BasisZ, MmPied(z1 - z0));
                Habiller(ext, nom, sousCat, mat, vis, new PlanRef[0]);
                return ext;
            }
            catch (Exception ex)
            {
                journal.Ligne("boîte libre ECHEC " + nom + " : " + ex.Message);
                return null;
            }
        }

        // Couronne extrudée le long de X : rectangle extérieur en YZ, moins un trou.
        Extrusion AnneauX(string nom, string sousCat, string mat, char vis,
            string x0, string x1, string y0, string y1, string z0, string z1,
            string iy0, string iy1, string iz0, string iz1)
        {
            try
            {
                PlanRef[] p = Pl(x0, x1, y0, y1, z0, z1, iy0, iy1, iz0, iz1);
                CurveArrArray profil = new CurveArrArray();
                profil.Append(RectYZ(p[0].Mm, p[2].Mm, p[3].Mm, p[4].Mm, p[5].Mm));
                profil.Append(RectYZ(p[0].Mm, p[7].Mm, p[6].Mm, p[9].Mm, p[8].Mm));
                Extrusion ext = Extruder(profil, P(p[0].Mm, p[2].Mm, p[4].Mm), XYZ.BasisX, MmPied(p[1].Mm - p[0].Mm));
                Habiller(ext, nom, sousCat, mat, vis, p);
                return ext;
            }
            catch (Exception ex)
            {
                journal.Ligne("anneau X ECHEC " + nom + " : " + ex.Message);
                return null;
            }
        }

        // Couronne extrudée le long de Y : rectangle extérieur en XZ, moins un trou.
        Extrusion AnneauY(string nom, string sousCat, string mat, char vis,
            string x0, string x1, string y0, string y1, string z0, string z1,
            string ix0, string ix1, string iz0, string iz1)
        {
            try
            {
                PlanRef[] p = Pl(x0, x1, y0, y1, z0, z1, ix0, ix1, iz0, iz1);
                CurveArrArray profil = new CurveArrArray();
                profil.Append(RectXZ(p[2].Mm, p[0].Mm, p[1].Mm, p[4].Mm, p[5].Mm));
                profil.Append(RectXZ(p[2].Mm, p[7].Mm, p[6].Mm, p[9].Mm, p[8].Mm));
                Extrusion ext = Extruder(profil, P(p[0].Mm, p[2].Mm, p[4].Mm), XYZ.BasisY, MmPied(p[3].Mm - p[2].Mm));
                Habiller(ext, nom, sousCat, mat, vis, p);
                return ext;
            }
            catch (Exception ex)
            {
                journal.Ligne("anneau Y ECHEC " + nom + " : " + ex.Message);
                return null;
            }
        }

        // Couronne extrudée le long de Z : rectangle extérieur en XY, moins un trou.
        Extrusion AnneauZ(string nom, string sousCat, string mat, char vis,
            string x0, string x1, string y0, string y1, string z0, string z1,
            string ix0, string ix1, string iy0, string iy1)
        {
            try
            {
                PlanRef[] p = Pl(x0, x1, y0, y1, z0, z1, ix0, ix1, iy0, iy1);
                CurveArrArray profil = new CurveArrArray();
                profil.Append(RectXY(p[0].Mm, p[1].Mm, p[2].Mm, p[3].Mm, p[4].Mm));
                profil.Append(RectXY(p[7].Mm, p[6].Mm, p[9].Mm, p[8].Mm, p[4].Mm));
                Extrusion ext = Extruder(profil, P(p[0].Mm, p[2].Mm, p[4].Mm), XYZ.BasisZ, MmPied(p[5].Mm - p[4].Mm));
                Habiller(ext, nom, sousCat, mat, vis, p);
                return ext;
            }
            catch (Exception ex)
            {
                journal.Ligne("anneau Z ECHEC " + nom + " : " + ex.Message);
                return null;
            }
        }

        // Cylindre d'axe Y (piquage), centre (x, z) en mm, entre deux plans Y.
        Extrusion CylindreY(string nom, string sousCat, string mat, double xMm, double zMm, double diametreMm, string y0, string y1)
        {
            try
            {
                PlanRef[] p = Pl(y0, y1);
                XYZ centre = P(xMm, p[0].Mm, zMm);
                double r = MmPied(diametreMm / 2);
                CurveArray cercle = new CurveArray();
                cercle.Append(Arc.Create(centre, r, 0, Math.PI, XYZ.BasisX, XYZ.BasisZ));
                cercle.Append(Arc.Create(centre, r, Math.PI, 2 * Math.PI, XYZ.BasisX, XYZ.BasisZ));
                Extrusion ext = Extruder(Un(cercle), centre, XYZ.BasisY, MmPied(p[1].Mm - p[0].Mm));
                Habiller(ext, nom, sousCat, mat, 'T', p);
                return ext;
            }
            catch (Exception ex)
            {
                journal.Ligne("cylindre ECHEC " + nom + " : " + ex.Message);
                return null;
            }
        }

        static CurveArrArray Un(CurveArray a)
        {
            CurveArrArray caa = new CurveArrArray();
            caa.Append(a);
            return caa;
        }

        void CreerGeometrie()
        {
            // Bâti TROX de 140 mm sous tout le corps, avec une lumière de levage par module sur chaque face.
            Boite("Bati", "chassis", "bati", 'T', "Corps_Gauche", "Corps_Droite", "Avant", "Arriere", "Dessous", "Haut_Chassis");
            for (int k = 0; k < 3; k++)
            {
                Boite("Levage_Acces_" + k, "chassis", "noir", 'M', "Levage" + k + "_X0", "Levage" + k + "_X1",
                    "Arriere", "Ext_Marquage", "Levage_Z0", "Levage_Z1");
                Boite("Levage_Avant_" + k, "chassis", "noir", 'M', "Levage" + k + "_X0", "Levage" + k + "_X1",
                    "Ext_Marquage_Avant", "Avant", "Levage_Z0", "Levage_Z1");
            }

            // Support (puntales) : longerons et traverses sous le bâti, masqués par défaut.
            foreach (Extrusion s in new[]
            {
                Boite("Support_Longeron_Av", "support", "support", 'T', "Corps_Gauche", "Corps_Droite", "Avant", "Support_Avant", "Support_Bas", "Dessous"),
                Boite("Support_Longeron_Ar", "support", "support", 'T', "Corps_Gauche", "Corps_Droite", "Support_Arriere", "Arriere", "Support_Bas", "Dessous"),
                Boite("Support_Traverse_G", "support", "support", 'T', "Corps_Gauche", "Support_Traverse_G", "Support_Avant", "Support_Arriere", "Support_Bas", "Dessous"),
                Boite("Support_Traverse_D", "support", "support", 'T', "Support_Traverse_D", "Corps_Droite", "Support_Avant", "Support_Arriere", "Support_Bas", "Dessous")
            })
                if (s != null) visibilites.Add(new KeyValuePair<Element, string>(s, "Afficher_Support"));

            // Caisson : plancher, toit, faces longues, joues d'extrémité percées de l'ouverture.
            Boite("Plancher", "panneaux", "panneau", 'T', "Peau_Gauche", "Peau_Droite", "Avant", "Arriere", "Haut_Chassis", "Peau_Bas");
            Boite("Toit", "panneaux", "panneau", 'T', "Peau_Gauche", "Peau_Droite", "Avant", "Arriere", "Peau_Haut", "Haut_Corps");
            Boite("Face_Avant", "panneaux", "panneau", 'T', "Peau_Gauche", "Peau_Droite", "Avant", "Peau_Avant", "Peau_Bas", "Peau_Haut");
            Boite("Face_Acces", "panneaux", "panneau", 'T', "Peau_Gauche", "Peau_Droite", "Peau_Arriere", "Arriere", "Peau_Bas", "Peau_Haut");
            Extrusion joueR = AnneauX("Joue_Reprise", "panneaux", "panneau", 'T', "Corps_Gauche", "Peau_Gauche", "Avant", "Arriere", "Haut_Chassis", "Haut_Corps",
                "Ouverture_Y_neg", "Ouverture_Y_pos", "Ouverture_Z_bas", "Ouverture_Z_haut");
            Extrusion joueS = AnneauX("Joue_Soufflage", "panneaux", "panneau", 'T', "Peau_Droite", "Corps_Droite", "Avant", "Arriere", "Haut_Chassis", "Haut_Corps",
                "Ouverture_Y_neg", "Ouverture_Y_pos", "Ouverture_Z_bas", "Ouverture_Z_haut");
            Extrusion joueRP = Boite("Joue_Reprise_Pleine", "panneaux", "panneau", 'T', "Corps_Gauche", "Peau_Gauche", "Avant", "Arriere", "Haut_Chassis", "Haut_Corps");
            Extrusion joueSP = Boite("Joue_Soufflage_Pleine", "panneaux", "panneau", 'T', "Peau_Droite", "Corps_Droite", "Avant", "Arriere", "Haut_Chassis", "Haut_Corps");
            if (joueR != null) visibilites.Add(new KeyValuePair<Element, string>(joueR, "Afficher_Ouverture_Entree"));
            if (joueS != null) visibilites.Add(new KeyValuePair<Element, string>(joueS, "Afficher_Ouverture_Sortie"));
            if (joueRP != null) visibilites.Add(new KeyValuePair<Element, string>(joueRP, "Afficher_Joue_Pleine_Entree"));
            if (joueSP != null) visibilites.Add(new KeyValuePair<Element, string>(joueSP, "Afficher_Joue_Pleine_Sortie"));

            // Profilés anthracite : lisses haute et basse, montants aux extrémités et aux jonctions de modules.
            string[,] faces = { { "Acces", "Arriere", "Ext_Profil" }, { "Avant", "Ext_Profil_Avant", "Avant" } };
            for (int f = 0; f < 2; f++)
            {
                string nf = faces[f, 0], y0 = faces[f, 1], y1 = faces[f, 2];
                Boite("Lisse_Basse_" + nf, "profils", "profil", 'T', "Corps_Gauche", "Corps_Droite", y0, y1, "Haut_Chassis", "Porte_Bas");
                Boite("Lisse_Haute_" + nf, "profils", "profil", 'T', "Corps_Gauche", "Corps_Droite", y0, y1, "Porte_Haut", "Haut_Corps");
                string[,] montants =
                {
                    { "Corps_Gauche", "Peau_Gauche" }, { "Peau_Droite", "Corps_Droite" },
                    { "Cadre_M1_Gauche", "Cadre_M1_Droite" }, { "Cadre_M2_Gauche", "Cadre_M2_Droite" },
                    { "Cadre_Sortie_Gauche", "Cadre_Sortie_Droite" }
                };
                for (int m = 0; m < montants.GetLength(0); m++)
                    Boite("Montant_" + nf + "_" + m, "profils", "profil", 'T', montants[m, 0], montants[m, 1], y0, y1, "Porte_Bas", "Porte_Haut");
            }
            AnneauX("Cadre_Extremite_Reprise", "profils", "profil", 'T', "Bride_Reprise_Int", "Corps_Gauche", "Avant", "Arriere", "Haut_Chassis", "Haut_Corps",
                "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut");
            AnneauX("Cadre_Extremite_Soufflage", "profils", "profil", 'T', "Corps_Droite", "Bride_Soufflage_Int", "Avant", "Arriere", "Haut_Chassis", "Haut_Corps",
                "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut");
            // La réservation de 60 mm sans registre ne doit pas se lire comme un cadre de piquage.
            MarquerVisibilitePrefixe("Cadre_Extremite_Reprise", "Afficher_Entree_Bout");
            MarquerVisibilitePrefixe("Cadre_Extremite_Soufflage", "Afficher_Soufflage_Bout");

            // Cadres intérieurs de jonction et cloison (visibles en coupe).
            AnneauX("Cadre_M1", "profils", "profil", 'T', "Cadre_M1_Gauche", "Cadre_M1_Droite", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut",
                "Trou_Y_neg", "Trou_Y_pos", "Trou_Z_bas", "Trou_Z_haut");
            AnneauX("Cadre_M2", "profils", "profil", 'T', "Cadre_M2_Gauche", "Cadre_M2_Droite", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut",
                "Trou_Y_neg", "Trou_Y_pos", "Trou_Z_bas", "Trou_Z_haut");
            AnneauX("Cadre_Sortie", "profils", "profil", 'T', "Cadre_Sortie_Gauche", "Cadre_Sortie_Droite", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut",
                "Trou_Y_neg", "Trou_Y_pos", "Trou_Z_bas", "Trou_Z_haut");
            Boite("Cloison", "panneaux", "panneau", 'F', "Cloison", "Cloison_Droite", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut");

            Registre("Reprise", "Gauche", "Bride_Reprise_Ext", "Bride_Reprise_Int", "Corps_Gauche", "Lame_Reprise_X0", "Lame_Reprise_X1", true);
            Registre("Soufflage", "Corps_Droite", "Bride_Soufflage_Int", "Bride_Soufflage_Ext", "Droite", "Lame_Soufflage_X0", "Lame_Soufflage_X1", false);
            RegistreAirNeuf();
            RegistreToit("Reprise", "RP");
            RegistreToit("Soufflage", "SF");
            MarquerVisibilitePrefixe("Bride_Ext_Reprise", "Afficher_Entree_Bout");
            MarquerVisibilitePrefixe("Bride_Int_Reprise", "Afficher_Entree_Bout");
            MarquerVisibilitePrefixe("Caisson_Reprise", "Afficher_Entree_Bout");
            MarquerVisibilitePrefixe("Lame_Reprise_", "Afficher_Entree_Bout");
            MarquerVisibilitePrefixe("Servomoteur_Reprise", "Afficher_Entree_Bout");
            MarquerVisibilitePrefixe("Bride_Ext_Soufflage", "Afficher_Soufflage_Bout");
            MarquerVisibilitePrefixe("Bride_Int_Soufflage", "Afficher_Soufflage_Bout");
            MarquerVisibilitePrefixe("Caisson_Soufflage", "Afficher_Soufflage_Bout");
            MarquerVisibilitePrefixe("Lame_Soufflage_", "Afficher_Soufflage_Bout");
            MarquerVisibilitePrefixe("Servomoteur_Soufflage", "Afficher_Soufflage_Bout");
            MarquerVisibilitePrefixe("Bride_Bas_Air_Neuf", "Afficher_AN_Toit");
            MarquerVisibilitePrefixe("Caisson_Air_Neuf", "Afficher_AN_Toit");
            MarquerVisibilitePrefixe("Bride_Haut_Air_Neuf", "Afficher_AN_Toit");
            MarquerVisibilitePrefixe("Lame_Air_Neuf_", "Afficher_AN_Toit");
            MarquerVisibilitePrefixe("Servomoteur_Air_Neuf", "Afficher_AN_Toit");
            MarquerVisibilitePrefixe("Toit_Reprise_", "Afficher_Toit_Reprise_Solide");
            MarquerVisibilitePrefixe("Toit_Soufflage_", "Afficher_Soufflage_Toit");

            for (int n = 1; n <= 4; n++)
            {
                Porte(n);
                if (n >= 3) MarquerVisibilitePrefixe("Porte" + n, "Afficher_Porte_" + n);
            }

            // Équipements internes : volumes symboliques, détail fin.
            Boite("Filtre_B", "internes", "interne", 'F', "Filtre_X0", "Filtre_X1", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut");
            Extrusion batC = Boite("Batterie_C", "internes", "interne", 'F', "BatterieC_X0", "BatterieC_X1", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut");
            Extrusion sep = Boite("Separateur", "internes", "interne", 'F', "Separateur_X0", "Separateur_X1", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut");
            Boite("Batterie_D", "internes", "interne", 'F', "BatterieD_X0", "BatterieD_X1", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut");
            Boite("Filtre_H", "internes", "interne", 'F', "HEPA_X0", "HEPA_X1", "Peau_Avant", "Peau_Arriere", "Peau_Bas", "Peau_Haut");
            Boite("Ventilateur_1", "internes", "interne", 'F', "Ventilateur_X0", "Ventilateur_X1", "Peau_Avant", "Vent_Y1", "Peau_Bas", "Peau_Haut");
            Boite("Ventilateur_2", "internes", "interne", 'F', "Ventilateur_X0", "Ventilateur_X1", "Vent_Y1", "Vent_Y2", "Peau_Bas", "Peau_Haut");
            Boite("Ventilateur_3", "internes", "interne", 'F', "Ventilateur_X0", "Ventilateur_X1", "Vent_Y2", "Peau_Arriere", "Peau_Bas", "Peau_Haut");
            if (batC != null) visibilites.Add(new KeyValuePair<Element, string>(batC, "Afficher_Hydraulique"));
            if (sep != null) visibilites.Add(new KeyValuePair<Element, string>(sep, "Afficher_Hydraulique"));

            // Coffret électrique et deux sectionneurs à poignée rouge (photos).
            Boite("Coffret", "elec", "coffret", 'T', "Coffret_X_neg", "Coffret_X_pos", "Arriere", "Ext_Coffret", "Coffret_Z0", "Coffret_Z1");
            Boite("Sectionneur_1", "elec", "coffret", 'M', "Inter1_X0", "Inter1_X1", "Arriere", "Ext_Interrupteur", "Inter_Z0", "Inter_Z1");
            Boite("Sectionneur_2", "elec", "coffret", 'M', "Inter2_X0", "Inter2_X1", "Arriere", "Ext_Interrupteur", "Inter_Z0", "Inter_Z1");
            Boite("Poignee_Sectionneur_1", "elec", "rouge", 'M', "Bouton1_X0", "Bouton1_X1", "Ext_Interrupteur", "Ext_Bouton", "Bouton_Z0", "Bouton_Z1");
            Boite("Poignee_Sectionneur_2", "elec", "rouge", 'M', "Bouton2_X0", "Bouton2_X1", "Ext_Interrupteur", "Ext_Bouton", "Bouton_Z0", "Bouton_Z1");

            // Piquages EG / EC, positionnés au droit de la batterie (détail « Orifices EG »), paramétriques.
            Extrusion p1 = Boite("Piquage_Depart_EG", "raccords", "tube", 'T', "Piquage_X0", "Piquage_X1", "Arriere", "Ext_Piquage", "Piquage_Dep_Z0", "Piquage_Dep_Z1");
            Extrusion p3 = Boite("Piquage_Retour_EG", "raccords", "tube", 'T', "Piquage_X0", "Piquage_X1", "Arriere", "Ext_Piquage", "Piquage_Ret_Z0", "Piquage_Ret_Z1");
            Extrusion p5 = Boite("Piquage_Condensats", "raccords", "tube", 'T', "Piquage_X0", "Piquage_X1", "Arriere", "Ext_Piquage", "Piquage_Cond_Z0", "Piquage_Cond_Z1");
            foreach (Extrusion px in new[] { p1, p3, p5 })
                if (px != null) visibilites.Add(new KeyValuePair<Element, string>(px, "Afficher_Hydraulique"));
            AccessoiresExterieurs();

            journal.Ligne("solides " + solides.Count);
        }

        // Ancien chemin de câbles toiture : retiré (demande client). Siphon non modélisé.
        void AccessoiresExterieurs()
        {
        }

        // Badge + textes TROX TECHNIK sur la face d'accès (comme sur la photo).
        void LogoTrox()
        {
            double y = plans["Ext_Profil"].Mm;
            // Position photo : panneau supérieur, module M2, près de la porte 3.
            double xC = 3180;
            double zC = plans["Haut_Chassis"].Mm + 1180;
            BoiteLibre("Logo_Badge", "logo", "badge", 'M', xC - 220, xC + 220, y, y + 3, zC - 55, zC + 70);
            // Lettres T R O X en volumes (le O à rainures horizontales évoque la grille du logo).
            double zT = zC + 8;
            double h = 42;
            double ep = 4;
            double y1 = y + 3;
            double y2 = y1 + ep;
            BoiteLibre("Logo_T", "logo", "trox", 'M', xC - 195, xC - 145, y1, y2, zT, zT + h);
            BoiteLibre("Logo_T_barre", "logo", "trox", 'M', xC - 210, xC - 130, y1, y2, zT + h - 10, zT + h);
            BoiteLibre("Logo_R_stem", "logo", "trox", 'M', xC - 115, xC - 100, y1, y2, zT, zT + h);
            BoiteLibre("Logo_R_top", "logo", "trox", 'M', xC - 115, xC - 55, y1, y2, zT + 28, zT + h);
            BoiteLibre("Logo_R_mid", "logo", "trox", 'M', xC - 115, xC - 70, y1, y2, zT + 18, zT + 28);
            BoiteLibre("Logo_R_leg", "logo", "trox", 'M', xC - 85, xC - 55, y1, y2, zT, zT + 20);
            // O = cadre + 5 lames (grille).
            BoiteLibre("Logo_O_g", "logo", "trox", 'M', xC - 35, xC - 22, y1, y2, zT, zT + h);
            BoiteLibre("Logo_O_d", "logo", "trox", 'M', xC + 22, xC + 35, y1, y2, zT, zT + h);
            BoiteLibre("Logo_O_h", "logo", "trox", 'M', xC - 35, xC + 35, y1, y2, zT + h - 8, zT + h);
            BoiteLibre("Logo_O_b", "logo", "trox", 'M', xC - 35, xC + 35, y1, y2, zT, zT + 8);
            for (int i = 0; i < 5; i++)
            {
                double zb = zT + 10 + i * 6;
                BoiteLibre("Logo_O_lame_" + i, "logo", "trox", 'M', xC - 18, xC + 18, y1, y2, zb, zb + 3);
            }
            BoiteLibre("Logo_X_a", "logo", "trox", 'M', xC + 55, xC + 70, y1, y2, zT, zT + h);
            BoiteLibre("Logo_X_b", "logo", "trox", 'M', xC + 100, xC + 115, y1, y2, zT, zT + h);
            BoiteLibre("Logo_X_c", "logo", "trox", 'M', xC + 70, xC + 100, y1, y2, zT + 16, zT + 26);
            // TECHNIK sous TROX.
            BoiteLibre("Logo_Technik", "logo", "trox", 'M', xC + 40, xC + 195, y1, y2, zC - 8, zC + 6);
            BoiteLibre("Logo_Slogan", "logo", "trox", 'M', xC - 160, xC + 160, y1, y2, zC - 42, zC - 28);
        }

        // Registre d'extrémité : bride extérieure, caisson, bride côté corps, 5 lames fermées, servomoteur.
        void Registre(string nom, string x0, string xb0, string xb1, string x1, string l0, string l1, bool raccordEnX0)
        {
            AnneauX((raccordEnX0 ? "Bride_Ext_" : "Bride_Int_") + nom, "registres", "galva", 'T', x0, xb0, "Bride_Y_neg", "Bride_Y_pos", "Bride_Z_bas", "Bride_Z_haut",
                "Ouverture_Y_neg", "Ouverture_Y_pos", "Ouverture_Z_bas", "Ouverture_Z_haut");
            AnneauX("Caisson_" + nom, "registres", "galva", 'T', xb0, xb1, "Paroi_Y_neg", "Paroi_Y_pos", "Paroi_Z_bas", "Paroi_Z_haut",
                "Ouverture_Y_neg", "Ouverture_Y_pos", "Ouverture_Z_bas", "Ouverture_Z_haut");
            AnneauX((raccordEnX0 ? "Bride_Int_" : "Bride_Ext_") + nom, "registres", "galva", 'T', xb1, x1, "Bride_Y_neg", "Bride_Y_pos", "Bride_Z_bas", "Bride_Z_haut",
                "Ouverture_Y_neg", "Ouverture_Y_pos", "Ouverture_Z_bas", "Ouverture_Z_haut");
            for (int k = 0; k < 5; k++)
            {
                string haut = k < 4 ? "Lame_Pas_" + (k + 1) : "Ouverture_Z_haut";
                Boite("Lame_" + nom + "_" + k, "registres", "galva", 'M', l0, l1, "Ouverture_Y_neg", "Ouverture_Y_pos", "Lame_Bas_" + k, haut);
            }
            Boite("Servomoteur_" + nom, "registres", "actionneur", 'M', xb0, xb1, "Paroi_Y_pos", "Actionneur_Y", "Ouverture_Z_bas", "Actionneur_Z");
        }

        // Registre d'air neuf A1 posé sur le toit : brides 421 × 776, caisson, 2 lames opposées, servomoteur.
        void RegistreAirNeuf()
        {
            AnneauZ("Bride_Bas_Air_Neuf", "registres", "galva", 'T', "AN_Bride_X0", "AN_Bride_X1", "AN_Bride_Y_neg", "AN_Bride_Y_pos", "Haut_Corps", "AN_Bride_Bas",
                "AN_X0", "AN_X1", "AN_Y_neg", "AN_Y_pos");
            AnneauZ("Caisson_Air_Neuf", "registres", "galva", 'T', "AN_Paroi_X0", "AN_Paroi_X1", "AN_Paroi_Y_neg", "AN_Paroi_Y_pos", "AN_Bride_Bas", "AN_Bride_Haut",
                "AN_X0", "AN_X1", "AN_Y_neg", "AN_Y_pos");
            AnneauZ("Bride_Haut_Air_Neuf", "registres", "galva", 'T', "AN_Bride_X0", "AN_Bride_X1", "AN_Bride_Y_neg", "AN_Bride_Y_pos", "AN_Bride_Haut", "AN_Haut",
                "AN_X0", "AN_X1", "AN_Y_neg", "AN_Y_pos");
            Boite("Lame_Air_Neuf_1", "registres", "galva", 'M', "AN_X0", "AN_Xm", "AN_Y_neg", "AN_Y_pos", "AN_Lame_Z0", "AN_Lame_Z1");
            Boite("Lame_Air_Neuf_2", "registres", "galva", 'M', "AN_Xm", "AN_X1", "AN_Y_neg", "AN_Y_pos", "AN_Lame_Z0", "AN_Lame_Z1");
            Boite("Servomoteur_Air_Neuf", "registres", "actionneur", 'M', "AN_X0", "AN_Xm", "AN_Paroi_Y_pos", "AN_Actionneur_Y", "AN_Bride_Bas", "AN_Bride_Haut");
        }

        // Registre de toiture (reprise ou soufflage), même principe que l'air neuf.
        void RegistreToit(string nom, string p)
        {
            AnneauZ("Toit_" + nom + "_BrideBas", "registres", "galva", 'T', p + "_Bride_X0", p + "_Bride_X1", p + "_Bride_Y_neg", p + "_Bride_Y_pos", "Haut_Corps", "AN_Bride_Bas",
                p + "_X0", p + "_X1", p + "_Y_neg", p + "_Y_pos");
            AnneauZ("Toit_" + nom + "_Caisson", "registres", "galva", 'T', p + "_Paroi_X0", p + "_Paroi_X1", p + "_Paroi_Y_neg", p + "_Paroi_Y_pos", "AN_Bride_Bas", "AN_Bride_Haut",
                p + "_X0", p + "_X1", p + "_Y_neg", p + "_Y_pos");
            AnneauZ("Toit_" + nom + "_BrideHaut", "registres", "galva", 'T', p + "_Bride_X0", p + "_Bride_X1", p + "_Bride_Y_neg", p + "_Bride_Y_pos", "AN_Bride_Haut", "AN_Haut",
                p + "_X0", p + "_X1", p + "_Y_neg", p + "_Y_pos");
        }

        // Porte fermée : vantail, hublot centré, poignées et charnières à cotes fixes (paramétriques).
        // Pas de BoiteLibre : tout doit suivre les plans lors du changement de type.
        void Porte(int n)
        {
            string p = "Porte" + n;
            AnneauY(p + "_Vantail", "portes", "porte", 'M', p + "_X0", p + "_X1", "Arriere", "Ext_Porte", "Porte_Bas", "Porte_Haut",
                p + "_Vitre_X0", p + "_Vitre_X1", "Vitre_Z0", "Vitre_Z1");
            Boite(p + "_Vitre", "hublots", "vitrage", 'M', p + "_Vitre_X0", p + "_Vitre_X1", "Arriere", "Ext_Vitre", "Vitre_Z0", "Vitre_Z1");
            AnneauY(p + "_Cadre_Hublot", "hublots", "noir", 'M', p + "_Hublot_X_neg", p + "_Hublot_X_pos", "Ext_Porte", "Ext_Hublot", "Hublot_Z0", "Hublot_Z1",
                p + "_Vitre_X0", p + "_Vitre_X1", "Vitre_Z0", "Vitre_Z1");
            Boite(p + "_Jambage_0", "profils", "profil", 'T', p + "_Jambage_X0", p + "_X0", "Arriere", "Ext_Profil", "Porte_Bas", "Porte_Haut");
            Boite(p + "_Jambage_1", "profils", "profil", 'T', p + "_X1", p + "_Jambage_X1", "Arriere", "Ext_Profil", "Porte_Bas", "Porte_Haut");
            // Poignées : boîtier fixe Largeur_Poignee × Hauteur_Poignee (pas d'étirement avec la porte).
            Boite(p + "_Poignee_Basse", "quincaillerie", "noir", 'M', p + "_Poignee_X0", p + "_X1", "Ext_Profil", "Ext_Poignee", "Poignee_Bas_Z0", "Poignee_Bas_Z1");
            Boite(p + "_Poignee_Haute", "quincaillerie", "noir", 'M', p + "_Poignee_X0", p + "_X1", "Ext_Profil", "Ext_Poignee", "Poignee_Haut_Z0", "Poignee_Haut_Z1");
            // Trois charnières paramétriques (bas / milieu / haut), largeur fixe.
            Boite(p + "_Charniere_Basse", "quincaillerie", "noir", 'M', p + "_X0", p + "_Charniere_X1", "Ext_Profil", "Ext_Charniere", "Poignee_Bas_Z0", "Poignee_Bas_Z1");
            Boite(p + "_Charniere_Haute", "quincaillerie", "noir", 'M', p + "_X0", p + "_Charniere_X1", "Ext_Profil", "Ext_Charniere", "Poignee_Haut_Z0", "Poignee_Haut_Z1");
            Boite(p + "_Charniere_Milieu", "quincaillerie", "noir", 'M', p + "_X0", p + "_Charniere_X1", "Ext_Profil", "Ext_Charniere", "Charniere_Milieu_Z_neg", "Charniere_Milieu_Z_pos");
        }

        // Flèches de sens d'air : jaune reprise, vert air neuf, bleu soufflage.
        // Le profil est esquissé sur le plan de référence hôte (il suit ce plan) et extrudé vers le plan extrémité.
        Extrusion Fleche(string nom, string mat, IList<XYZ> pts, XYZ sens, double epaisseurMm, string hote, string extremite)
        {
            try
            {
                ReferencePlane rp = plans[hote].Plan;
                SketchPlane esquisse = SketchPlane.Create(doc, rp.Id);
                double signe = esquisse.GetPlane().Normal.DotProduct(sens) >= 0 ? 1 : -1;
                Extrusion e;
                try
                {
                    e = doc.FamilyCreate.NewExtrusion(true, Un(Polygone(pts)), esquisse, signe * MmPied(epaisseurMm));
                }
                catch
                {
                    List<XYZ> inverse = pts.Reverse().ToList();
                    e = doc.FamilyCreate.NewExtrusion(true, Un(Polygone(inverse)), esquisse, signe * MmPied(epaisseurMm));
                }
                Habiller(e, nom, "sens", mat, 'T', Pl(extremite));
                visibilites.Add(new KeyValuePair<Element, string>(e, "Afficher_Sens_Air"));
                return e;
            }
            catch (Exception ex)
            {
                journal.Ligne("flèche ECHEC " + nom + " : " + ex.Message);
                return null;
            }
        }

        // Flèche horizontale dans le plan XZ à y donné, pointe vers +X.
        List<XYZ> FlecheXZ(double y, double x0, double x1, double zc, double demiCorps, double demiTete, double tete)
        {
            double xt = x1 - tete;
            return new List<XYZ>
            {
                P(x0, y, zc - demiCorps), P(xt, y, zc - demiCorps), P(xt, y, zc - demiTete), P(x1, y, zc),
                P(xt, y, zc + demiTete), P(xt, y, zc + demiCorps), P(x0, y, zc + demiCorps)
            };
        }

        void Fleches()
        {
            double demi = LireMm("Largeur") / 2;
            double z = LireMm("Hauteur_Chassis") + LireMm("Hauteur");
            double ep = LireMm("Saillie_Marquage");
            double zc = LireMm("Hauteur_Chassis") + 865;

            // Face d'accès et face opposée : reprise sur le panneau fixe filtre/batterie, soufflage sur le panneau du module 3.
            Fleche("Fleche_Reprise_Acces", "reprise", FlecheXZ(demi, 790, 1200, zc, 30, 70, 120), XYZ.BasisY, ep, "Arriere", "Ext_Marquage");
            Fleche("Fleche_Soufflage_Acces", "soufflage", FlecheXZ(demi, 4545, 4745, zc, 30, 70, 100), XYZ.BasisY, ep, "Arriere", "Ext_Marquage");
            Fleche("Fleche_Reprise_Avant", "reprise", FlecheXZ(-demi, 790, 1200, zc, 30, 70, 120), -XYZ.BasisY, ep, "Avant", "Ext_Marquage_Avant");
            Fleche("Fleche_Soufflage_Avant", "soufflage", FlecheXZ(-demi, 4545, 4745, zc, 30, 70, 100), -XYZ.BasisY, ep, "Avant", "Ext_Marquage_Avant");

            // Air neuf : flèche vers le bas sur la paroi du registre A1, côté accès.
            double yAn = LireMm("Largeur_Registre_AN") / 2 + LireMm("Paroi_Registre");
            double xa = LireMm("Position_Registre_AN") + LireMm("Longueur_Registre_AN") / 2 + 20;
            double xb = LireMm("Position_Registre_AN") + LireMm("Longueur_Registre_AN") - 10;
            double xm = (xa + xb) / 2;
            double zb = z + LireMm("Epaisseur_Bride_AN") + 5;
            double zh = z + LireMm("Hauteur_Registre_AN") - LireMm("Epaisseur_Bride_AN") - 5;
            Fleche("Fleche_Air_Neuf", "neuf", new List<XYZ>
            {
                P(xm - 20, yAn, zh), P(xm + 20, yAn, zh), P(xm + 20, yAn, zb + 60), P(xb, yAn, zb + 60),
                P(xm, yAn, zb), P(xa, yAn, zb + 60), P(xm - 20, yAn, zb + 60)
            }, XYZ.BasisY, ep, "AN_Paroi_Y_pos", "AN_Marquage_Y");

            // Toit : grandes flèches de reprise et de soufflage sur l'axe.
            Fleche("Fleche_Reprise_Toit", "reprise", new List<XYZ>
            {
                P(760, -60, z), P(1100, -60, z), P(1100, -150, z), P(1300, 0, z), P(1100, 150, z), P(1100, 60, z), P(760, 60, z)
            }, XYZ.BasisZ, ep, "Haut_Corps", "Ext_Toit");
            Fleche("Fleche_Soufflage_Toit", "soufflage", new List<XYZ>
            {
                P(4400, -60, z), P(4740, -60, z), P(4740, -150, z), P(4940, 0, z), P(4740, 150, z), P(4740, 60, z), P(4400, 60, z)
            }, XYZ.BasisZ, ep, "Haut_Corps", "Ext_Toit");
        }

        // ------------------------------------------------------------------ textes 3D
        void CreerTextes()
        {
            ModelTextType type = null;
            try
            {
                ModelTextType base0 = new FilteredElementCollector(doc).OfClass(typeof(ModelTextType)).Cast<ModelTextType>().FirstOrDefault();
                if (base0 == null) { journal.Ligne("texte : aucun type de texte 3D"); return; }
                type = base0.Duplicate("CTA 90 mm") as ModelTextType ?? base0;
                Parameter taille = type.get_Parameter(BuiltInParameter.TEXT_SIZE) ?? type.LookupParameter("Text Size") ?? type.LookupParameter("Taille du texte");
                if (taille != null) taille.Set(MmPied(90));
                else journal.Ligne("type texte : paramètre de taille introuvable");
            }
            catch (Exception ex) { journal.Ligne("type texte " + ex.Message); }
            if (type == null) return;

            double z = LireMm("Hauteur_Chassis") + LireMm("Hauteur");
            // Sur le toit, lisibles depuis le côté accès : X du texte vers -X, haut du texte vers -Y.
            TexteToit(type, "REPRISE", 1030, 420, z);
            TexteToit(type, "SOUFFLAGE", 4670, 420, z);
            TexteToit(type, "AIR NEUF", 770, 620, z);
        }

        void TexteToit(ModelTextType type, string texte, double xMm, double yMm, double zMm)
        {
            try
            {
                // NewModelText ajoute la position à l'origine du plan d'esquisse.
                Plane plan = Plane.CreateByOriginAndBasis(new XYZ(0, 0, MmPied(zMm)), -XYZ.BasisX, -XYZ.BasisY);
                SketchPlane esquisse = SketchPlane.Create(doc, plan);
                ModelText mt = doc.FamilyCreate.NewModelText(texte, type, esquisse, P(xMm, yMm, 0), HorizontalAlign.Center, MmPied(3));
                doc.Regenerate();
                BoundingBoxXYZ bb = mt.get_BoundingBox(null);
                if (bb != null)
                    journal.Ligne("texte " + texte + " min (" + PiedMm(bb.Min.X - origineX).ToString("0") + "," + PiedMm(bb.Min.Y - origineY).ToString("0") + "," + PiedMm(bb.Min.Z).ToString("0")
                        + ") max (" + PiedMm(bb.Max.X - origineX).ToString("0") + "," + PiedMm(bb.Max.Y - origineY).ToString("0") + "," + PiedMm(bb.Max.Z).ToString("0") + ")");
                try { mt.Subcategory = sousCats["sens"]; } catch { }
                try { fm.AssociateElementParameterToFamilyParameter(mt.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), materiaux["marquage"]); } catch { }
                visibilites.Add(new KeyValuePair<Element, string>(mt, "Afficher_Sens_Air"));
            }
            catch (Exception ex) { journal.Ligne("texte ECHEC " + texte + " : " + ex.Message); }
        }

        void MarquerVisibilitePrefixe(string prefixe, string paramVisibilite)
        {
            foreach (Solide s in solides)
            {
                if (s == null || s.E == null || s.Nom == null) continue;
                if (s.Nom.StartsWith(prefixe, StringComparison.Ordinal))
                    visibilites.Add(new KeyValuePair<Element, string>(s.E, paramVisibilite));
            }
        }

        void AssocierVisibilites()
        {
            int ok = 0;
            foreach (KeyValuePair<Element, string> kv in visibilites)
            {
                try
                {
                    Parameter pv = kv.Key.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                    if (pv == null) continue;
                    fm.AssociateElementParameterToFamilyParameter(pv, parametres[kv.Value]);
                    ok++;
                }
                catch (Exception ex) { journal.Ligne("visibilité " + ex.Message); }
            }
            journal.Ligne("visibilités liées " + ok + "/" + visibilites.Count);
        }

        // ------------------------------------------------------------------ contraintes
        void Contraindre()
        {
            int i = 0;
            foreach (Solide s in solides)
            {
                ContraindreSolide(s);
                i++;
                if (i % 25 == 0) journal.Ligne("contrainte " + i + "/" + solides.Count);
            }
            journal.Ligne("alignements " + alignementsOk + " ok, " + alignementsEchec + " echec");
        }

        void ContraindreSolide(Solide s)
        {
            Options opt = new Options();
            opt.ComputeReferences = true;
            GeometryElement ge;
            try { ge = s.E.get_Geometry(opt); }
            catch (Exception ex) { journal.Ligne("géométrie " + s.Nom + " " + ex.Message); return; }
            if (ge == null) return;
            foreach (GeometryObject go in ge)
            {
                Solid so = go as Solid;
                if (so == null) continue;
                foreach (Face f in so.Faces)
                {
                    PlanarFace face = f as PlanarFace;
                    if (face == null) continue;
                    char axe;
                    double pos;
                    if (Math.Abs(face.FaceNormal.X) > 0.999) { axe = 'X'; pos = face.Origin.X - origineX; }
                    else if (Math.Abs(face.FaceNormal.Y) > 0.999) { axe = 'Y'; pos = face.Origin.Y - origineY; }
                    else if (Math.Abs(face.FaceNormal.Z) > 0.999) { axe = 'Z'; pos = face.Origin.Z; }
                    else continue;
                    double mm = PiedMm(pos);
                    PlanRef meilleur = null;
                    double ecart = 1.5;
                    foreach (PlanRef p in s.Cibles)
                    {
                        if (p.Axe != axe) continue;
                        double dd = Math.Abs(p.Mm - mm);
                        if (dd < ecart) { ecart = dd; meilleur = p; }
                    }
                    if (meilleur != null) Aligner(s.Nom, meilleur, face);
                }
            }
        }

        void Aligner(string solide, PlanRef plan, PlanarFace face)
        {
            try
            {
                View vue = plan.Axe == 'Z' ? vueFace : vuePlan;
                doc.FamilyCreate.NewAlignment(vue, RefGeom(plan, vue), face.Reference);
                alignementsOk++;
            }
            catch (Exception ex)
            {
                alignementsEchec++;
                if (alignementsEchec <= 20)
                    journal.Ligne("alignement " + solide + " / " + plan.Nom + " : " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ traits du DXF et symboles
        void CreerLignesSymboliques()
        {
            int n = 0;
            n += LignesPlan(Path.Combine(dossierTraits, "lignes_plan.txt"));
            n += LignesFace(Path.Combine(dossierTraits, "lignes_elevation.txt"));
            journal.Ligne("traits symboliques " + n);
        }

        FamilyElementVisibility VisibiliteTraits()
        {
            FamilyElementVisibility v = new FamilyElementVisibility(FamilyElementVisibilityType.ViewSpecific);
            v.IsShownInCoarse = false;
            v.IsShownInMedium = true;
            v.IsShownInFine = true;
            return v;
        }

        bool Trait(SketchPlane esquisse, XYZ a, XYZ b, string sousCat, bool tousNiveaux)
        {
            try
            {
                SymbolicCurve c = doc.FamilyCreate.NewSymbolicCurve(Line.CreateBound(a, b), esquisse);
                c.LineStyle = sousCats[sousCat].GetGraphicsStyle(GraphicsStyleType.Projection);
                FamilyElementVisibility v = VisibiliteTraits();
                if (tousNiveaux) v.IsShownInCoarse = true;
                c.SetVisibility(v);
                return true;
            }
            catch { return false; }
        }

        // Plan DXF : bord bas du plan = face Y négative, bord haut (piquages) = côté accès.
        int LignesPlan(string fichier)
        {
            if (!File.Exists(fichier)) return 0;
            SketchPlane esquisse = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(origineX, origineY, MmPied(1))));
            int n = 0;
            foreach (string ligne in File.ReadAllLines(fichier))
            {
                double[] v = Lire4(ligne);
                if (v == null) continue;
                if (Trait(esquisse, P(v[0], v[1] - 1160, 1), P(v[2], v[3] - 1160, 1), "traits", false)) n++;
            }
            return n;
        }

        // Élévation DXF : vue depuis la face Y négative (projection européenne), reprise à gauche.
        int LignesFace(string fichier)
        {
            if (!File.Exists(fichier)) return 0;
            double y = -LireMm("Largeur") / 2;
            SketchPlane esquisse = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(XYZ.BasisY, P(0, y, 0)));
            int n = 0;
            foreach (string ligne in File.ReadAllLines(fichier))
            {
                double[] v = Lire4(ligne);
                if (v == null) continue;
                if (Trait(esquisse, P(v[0], y, v[1]), P(v[2], y, v[3]), "traits", false)) n++;
            }
            return n;
        }

        // Symboles de flux en plan : flèches de reprise et de soufflage, croix sur le registre d'air neuf.
        int SymbolesFlux()
        {
            SketchPlane esquisse = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(origineX, origineY, MmPied(2))));
            double lt = LireMm("Longueur_M1") + LireMm("Longueur_M2") + LireMm("Longueur_M3")
                + LireMm("Longueur_Registre_Entree") + LireMm("Longueur_Registre");
            int n = 0;
            foreach (double[] f in new[] { new[] { -900.0, -150.0 }, new[] { lt + 150, lt + 900 } })
            {
                if (Trait(esquisse, P(f[0], 0, 2), P(f[1], 0, 2), "sens", true)) n++;
                if (Trait(esquisse, P(f[1], 0, 2), P(f[1] - 180, 110, 2), "sens", true)) n++;
                if (Trait(esquisse, P(f[1], 0, 2), P(f[1] - 180, -110, 2), "sens", true)) n++;
            }
            double x0 = LireMm("Position_Registre_AN"), x1 = x0 + LireMm("Longueur_Registre_AN");
            double y1 = LireMm("Largeur_Registre_AN") / 2;
            if (Trait(esquisse, P(x0, -y1, 2), P(x1, y1, 2), "sens", true)) n++;
            if (Trait(esquisse, P(x0, y1, 2), P(x1, -y1, 2), "sens", true)) n++;
            return n;
        }

        static double[] Lire4(string ligne)
        {
            string[] m = ligne.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (m.Length < 4) return null;
            double[] v = new double[4];
            for (int i = 0; i < 4; i++)
                if (!double.TryParse(m[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i])) return null;
            if (Math.Abs(v[0] - v[2]) + Math.Abs(v[1] - v[3]) < 1) return null;
            return v;
        }

        // ------------------------------------------------------------------ connecteurs
        PlanarFace FaceExtreme(string nom, XYZ normal)
        {
            Extrusion e;
            if (!nommes.TryGetValue(nom, out e) || e == null) return null;
            Options o = new Options();
            o.ComputeReferences = true;
            PlanarFace meilleur = null;
            double meilleurD = double.MinValue;
            foreach (GeometryObject go in e.get_Geometry(o))
            {
                Solid s = go as Solid;
                if (s == null) continue;
                foreach (Face f in s.Faces)
                {
                    PlanarFace pf = f as PlanarFace;
                    if (pf == null || pf.FaceNormal.DotProduct(normal) < 0.9) continue;
                    double d = pf.Origin.DotProduct(normal);
                    if (d > meilleurD) { meilleurD = d; meilleur = pf; }
                }
            }
            return meilleur;
        }

        void Regler(Element e, BuiltInParameter bip, double v)
        {
            try { Parameter p = e.get_Parameter(bip); if (p != null && !p.IsReadOnly) p.Set(v); }
            catch (Exception ex) { journal.Ligne(bip + " " + ex.Message); }
        }

        void Regler(Element e, BuiltInParameter bip, int v)
        {
            try { Parameter p = e.get_Parameter(bip); if (p != null && !p.IsReadOnly) p.Set(v); }
            catch (Exception ex) { journal.Ligne(bip + " " + ex.Message); }
        }

        void Regler(Element e, BuiltInParameter bip, string v)
        {
            try { Parameter p = e.get_Parameter(bip); if (p != null && !p.IsReadOnly) p.Set(v); }
            catch (Exception ex) { journal.Ligne(bip + " " + ex.Message); }
        }

        void Lier(Element e, BuiltInParameter bip, string parametre, string quoi)
        {
            try { fm.AssociateElementParameterToFamilyParameter(e.get_Parameter(bip), parametres[parametre]); }
            catch (Exception ex) { journal.Ligne(quoi + " → " + parametre + " : " + ex.Message); }
        }

        // Connecteur rectangulaire : la largeur suit l'axe de BasisX du connecteur.
        bool ConnecteurGaine(string support, XYZ normal, DuctSystemType circuit, FlowDirectionType sens,
            string description, Dictionary<char, string> tailles, string debit, string visibilite)
        {
            try
            {
                PlanarFace face = FaceExtreme(support, normal);
                if (face == null) { journal.Ligne("connecteur sans face " + description); return false; }
                ConnectorElement ce = ConnectorElement.CreateDuctConnector(doc, circuit, ConnectorProfileType.Rectangular, face.Reference);
                XYZ bx = ce.CoordinateSystem.BasisX;
                XYZ by = ce.CoordinateSystem.BasisY;
                string pl = tailles[AxeDe(bx)];
                string ph = tailles[AxeDe(by)];
                Regler(ce, BuiltInParameter.CONNECTOR_WIDTH, PiedParam(pl));
                Regler(ce, BuiltInParameter.CONNECTOR_HEIGHT, PiedParam(ph));
                Lier(ce, BuiltInParameter.CONNECTOR_WIDTH, pl, "largeur " + description);
                Lier(ce, BuiltInParameter.CONNECTOR_HEIGHT, ph, "hauteur " + description);
                Regler(ce, BuiltInParameter.RBS_DUCT_FLOW_DIRECTION_PARAM, (int)sens);
                Regler(ce, BuiltInParameter.RBS_DUCT_FLOW_CONFIGURATION_PARAM, (int)DuctFlowConfigurationType.Preset);
                Regler(ce, BuiltInParameter.RBS_CONNECTOR_DESCRIPTION, description);
                Lier(ce, BuiltInParameter.RBS_DUCT_FLOW_PARAM, debit, "débit " + description);
                Parameter perte = ce.get_Parameter(BuiltInParameter.RBS_PRESSURE_DROP);
                if (perte != null && !perte.IsReadOnly) Lier(ce, BuiltInParameter.RBS_PRESSURE_DROP, "Perte_Charge", "perte " + description);
                if (visibilite != null)
                {
                    try
                    {
                        Parameter pv = ce.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                        if (pv != null)
                            fm.AssociateElementParameterToFamilyParameter(pv, parametres[visibilite]);
                        else
                            journal.Ligne("visibilité connecteur absente " + description);
                    }
                    catch (Exception exv) { journal.Ligne("visibilité connecteur " + description + " : " + exv.Message); }
                }
                journal.Ligne("connecteur gaine OK " + description + "  " + LireMm(pl).ToString("0") + "×" + LireMm(ph).ToString("0")
                    + "  normale (" + ce.CoordinateSystem.BasisZ.X.ToString("0") + "," + ce.CoordinateSystem.BasisZ.Y.ToString("0") + "," + ce.CoordinateSystem.BasisZ.Z.ToString("0") + ")"
                    + "  visibilité " + (visibilite ?? "toujours"));
                return true;
            }
            catch (Exception ex)
            {
                journal.Ligne("connecteur ECHEC " + description + " : " + ex.Message);
                return false;
            }
        }

        static char AxeDe(XYZ v)
        {
            if (Math.Abs(v.X) > 0.9) return 'X';
            if (Math.Abs(v.Y) > 0.9) return 'Y';
            return 'Z';
        }

        void ConnecteurTube(string support, PipeSystemType circuit, FlowDirectionType sens, string description, string rayon, string debit, string visibilite)
        {
            try
            {
                PlanarFace face = FaceExtreme(support, XYZ.BasisY);
                if (face == null) { journal.Ligne("connecteur sans face " + description); return; }
                ConnectorElement ce = ConnectorElement.CreatePipeConnector(doc, circuit, face.Reference);
                Regler(ce, BuiltInParameter.CONNECTOR_RADIUS, PiedParam(rayon));
                string diametre = rayon.Replace("Rayon_", "Diametre_");
                Parameter pd = ce.get_Parameter(BuiltInParameter.CONNECTOR_DIAMETER);
                if (pd != null && fm.CanElementParameterBeAssociated(pd))
                    Lier(ce, BuiltInParameter.CONNECTOR_DIAMETER, diametre, "diamètre " + description);
                else
                    Lier(ce, BuiltInParameter.CONNECTOR_RADIUS, rayon, "rayon " + description);
                Regler(ce, BuiltInParameter.RBS_PIPE_FLOW_DIRECTION_PARAM, (int)sens);
                Regler(ce, BuiltInParameter.RBS_PIPE_FLOW_CONFIGURATION_PARAM, (int)PipeFlowConfigurationType.Preset);
                Regler(ce, BuiltInParameter.RBS_CONNECTOR_DESCRIPTION, description);
                if (debit != null) Lier(ce, BuiltInParameter.RBS_PIPE_FLOW_PARAM, debit, "débit " + description);
                if (visibilite != null)
                {
                    try
                    {
                        Parameter pv = ce.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                        if (pv != null)
                            fm.AssociateElementParameterToFamilyParameter(pv, parametres[visibilite]);
                        else
                            visibilites.Add(new KeyValuePair<Element, string>(ce, visibilite));
                    }
                    catch (Exception exv) { journal.Ligne("visibilité connecteur " + description + " : " + exv.Message); }
                }
                journal.Ligne("connecteur tube OK " + description + "  DN " + (2 * LireMm(rayon)).ToString("0"));
            }
            catch (Exception ex) { journal.Ligne("connecteur ECHEC " + description + " : " + ex.Message); }
        }

        void CreerConnecteurs()
        {
            doc.Regenerate();
            Dictionary<char, string> bout = new Dictionary<char, string> { { 'Y', "Largeur_Ouverture" }, { 'Z', "Hauteur_Ouverture" }, { 'X', "Largeur_Ouverture" } };
            Dictionary<char, string> toit = new Dictionary<char, string> { { 'Y', "Largeur_Registre_AN" }, { 'X', "Longueur_Registre_AN" }, { 'Z', "Longueur_Registre_AN" } };
            // Les connecteurs de gaine natifs n'ont pas de paramètre Visible.
            // Chaque piquage est une famille imbriquée partagée, dont la visibilité suit le type.
            bool pEntree = ChargerPiquage("CTA_Piquage_Entree.rfa", out symboleEntree);
            bool pSortie = ChargerPiquage("CTA_Piquage_Sortie.rfa", out symboleSortie);
            if (!pEntree || !pSortie)
                journal.Ligne("piquage imbriqué absent — les connecteurs de gaine ne seront pas posés");
            PoserPiquage(symboleEntree, "Bride_Ext_Reprise", -XYZ.BasisX,
                "REPRISE / AIR EXTRAIT — raccord de bout", "Largeur_Ouverture", "Hauteur_Ouverture", "Afficher_Reprise_Bout");
            PoserPiquage(symboleEntree, "Bride_Ext_Reprise", -XYZ.BasisX,
                "AIR NEUF — raccord de bout", "Largeur_Ouverture", "Hauteur_Ouverture", "Afficher_AN_Bout");
            PoserPiquage(symboleSortie, "Bride_Ext_Soufflage", XYZ.BasisX,
                "SOUFFLAGE / AIR REJETE — raccord de bout", "Largeur_Ouverture", "Hauteur_Ouverture", "Afficher_Soufflage_Bout");
            PoserPiquage(symboleEntree, "Bride_Haut_Air_Neuf", XYZ.BasisZ,
                "AIR NEUF — registre de toiture", "Longueur_Registre_AN", "Largeur_Registre_AN", "Afficher_AN_Toit");
            PoserPiquage(symboleEntree, "Toit_Reprise_BrideHaut", XYZ.BasisZ,
                "REPRISE / AIR EXTRAIT — registre de toiture", "Longueur_Reprise_Toit", "Largeur_Reprise_Toit", "Afficher_Toit_Reprise_Solide");
            PoserPiquage(symboleEntree, "Bride_Haut_Air_Neuf", XYZ.BasisZ,
                "REPRISE / AIR EXTRAIT — registre de toiture commun", "Longueur_Registre_AN", "Largeur_Registre_AN", "Afficher_Conn_Reprise_Toit_Commun");
            PoserPiquage(symboleSortie, "Toit_Soufflage_BrideHaut", XYZ.BasisZ,
                "SOUFFLAGE / AIR REJETE — registre de toiture", "Longueur_Soufflage_Toit", "Largeur_Soufflage_Toit", "Afficher_Soufflage_Toit");
            journal.Ligne("connecteurs gaine référence CTA 01 attendus visibles : reprise toiture, air neuf toiture, soufflage toiture");

            ConnecteurTube("Piquage_Depart_EG", PipeSystemType.SupplyHydronic, FlowDirectionType.In,
                "Batterie froide C — entrée eau glacée 2 1/2\"", "Rayon_Batterie", "Débit_Eau_Glacée", "Afficher_Hydraulique");
            ConnecteurTube("Piquage_Retour_EG", PipeSystemType.ReturnHydronic, FlowDirectionType.Out,
                "Batterie froide C — sortie eau glacée 2 1/2\"", "Rayon_Batterie", "Débit_Eau_Glacée", "Afficher_Hydraulique");
            ConnecteurTube("Piquage_Condensats", PipeSystemType.Sanitary, FlowDirectionType.Out,
                "Évacuation des condensats (bac batterie et séparateur)", "Rayon_Condensats", null, "Afficher_Hydraulique");

            try
            {
                PlanarFace face = FaceExtreme("Coffret", XYZ.BasisY);
                ConnectorElement ce = ConnectorElement.CreateElectricalConnector(doc, ElectricalSystemType.PowerBalanced, face.Reference);
                Regler(ce, BuiltInParameter.RBS_ELEC_VOLTAGE, PiedParam("Tension"));
                Regler(ce, BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES, 3);
                Regler(ce, BuiltInParameter.RBS_ELEC_APPARENT_LOAD, PiedParam("Puissance_Apparente"));
                Lier(ce, BuiltInParameter.RBS_ELEC_VOLTAGE, "Tension", "tension");
                Lier(ce, BuiltInParameter.RBS_ELEC_APPARENT_LOAD, "Puissance_Apparente", "puissance apparente");
                Regler(ce, BuiltInParameter.RBS_CONNECTOR_DESCRIPTION, "Alimentation 400 V tri — 60,6 kW (batterie D 45 kW + ventilateurs 3 × 5,2 kW)");
                journal.Ligne("connecteur électrique OK");
            }
            catch (Exception ex) { journal.Ligne("connecteur électrique ECHEC " + ex.Message); }
        }

        // ------------------------------------------------------------------ contrôle de flexion (annulé ensuite)
        double Position(string nom)
        {
            PlanRef plan = plans[nom];
            XYZ p = plan.Plan.BubbleEnd;
            if (plan.Axe == 'X') return PiedMm(p.X - origineX);
            if (plan.Axe == 'Y') return PiedMm(p.Y - origineY);
            return PiedMm(p.Z);
        }

        int SolidesInvalides(bool diagnostic = false)
        {
            int n = 0;
            List<string> noms = new List<string>();
            Options o = new Options();
            foreach (Solide s in solides)
            {
                bool ok = false;
                string pourquoi = "";
                try
                {
                    if (!s.E.IsValidObject) pourquoi = " supprimé";
                    else
                    {
                        GeometryElement ge = s.E.get_Geometry(o);
                        if (ge == null) pourquoi = " sans géométrie";
                        else
                            foreach (GeometryObject go in ge)
                            {
                                Solid so = go as Solid;
                                if (so != null && so.Volume > 1e-9) ok = true;
                                else if (so != null) pourquoi = " volume " + so.Volume;
                            }
                    }
                }
                catch (Exception ex) { pourquoi = " " + ex.Message; }
                if (!ok || (diagnostic && s.Nom == "Fleche_Reprise_Acces"))
                {
                    if (!ok) n++;
                    try
                    {
                        BoundingBoxXYZ bb = s.E.get_BoundingBox(null);
                        pourquoi += string.Format(" début {0:0.0} fin {1:0.0} solide={2}", PiedMm(s.E.StartOffset), PiedMm(s.E.EndOffset), s.E.IsSolid);
                        if (bb != null)
                            pourquoi += string.Format(" bb ({0:0},{1:0},{2:0})-({3:0},{4:0},{5:0})", PiedMm(bb.Min.X), PiedMm(bb.Min.Y), PiedMm(bb.Min.Z), PiedMm(bb.Max.X), PiedMm(bb.Max.Y), PiedMm(bb.Max.Z));
                        foreach (CurveArray ca in s.E.Sketch.Profile)
                            foreach (Curve c in ca)
                                pourquoi += string.Format(" [{0:0},{1:0}]", PiedMm(c.GetEndPoint(0).X), PiedMm(c.GetEndPoint(0).Z));
                    }
                    catch (Exception ex) { pourquoi += " diag " + ex.Message; }
                    noms.Add(s.Nom + pourquoi);
                }
            }
            if (noms.Count > 0) journal.Ligne("   solides : " + string.Join(" | ", noms));
            return n;
        }

        void ControlerFlexion()
        {
            string[][] tests =
            {
                new[] { "Longueur_Registre_Entree", "Corps_Gauche" },
                new[] { "Longueur_Registre", "Droite" },
                new[] { "Largeur", "Arriere" },
                new[] { "Hauteur", "Haut_Corps" },
                new[] { "Longueur_M1", "Jonction_M1" },
                new[] { "Longueur_M2", "Jonction_M2" },
                new[] { "Longueur_M3", "Corps_Droite" },
                new[] { "Hauteur_Chassis", "Haut_Chassis" },
                new[] { "Epaisseur_Panneau", "Peau_Gauche" },
                new[] { "Largeur_Ouverture", "Ouverture_Y_pos" },
                new[] { "Hauteur_Ouverture", "Ouverture_Z_haut" },
                new[] { "Position_Porte_2", "Porte2_X0" },
                new[] { "Largeur_Porte_4", "Porte4_X1" },
                new[] { "Taille_Hublot", "Porte1_Hublot_X_pos" },
                new[] { "Position_Registre_AN", "AN_X0" },
                new[] { "Largeur_Registre_AN", "AN_Y_pos" },
                new[] { "Largeur_Coffret", "Coffret_X_pos" },
                new[] { "Largeur_Poignee", "Porte1_Poignee_X0" },
                new[] { "Taille_Hublot", "Hublot_Z_pos" }
            };
            using (Transaction t = new Transaction(doc, "Flexion"))
            {
                t.SetFailureHandlingOptions(Options(t));
                t.Start();
                journal.Ligne("solides invalides au départ : " + SolidesInvalides(true));
                foreach (string[] test in tests)
                {
                    FamilyParameter p = parametres[test[0]];
                    double avant = Valeur(p);
                    double pos0 = Position(test[1]);
                    try
                    {
                        fm.Set(p, avant * 1.1);
                        doc.Regenerate();
                        double pos1 = Position(test[1]);
                        int invalides = SolidesInvalides();
                        bool bouge = Math.Abs(pos1 - pos0) > 0.5;
                        journal.Ligne("flexion " + test[0] + "  " + test[1] + " " + pos0.ToString("0.0") + " -> " + pos1.ToString("0.0")
                            + (bouge ? " OK" : " INERTE") + (invalides > 0 ? "  solides invalides " + invalides : ""));
                        fm.Set(p, avant);
                        doc.Regenerate();
                    }
                    catch (Exception ex)
                    {
                        journal.Ligne("flexion ECHEC " + test[0] + " : " + ex.Message);
                        try { fm.Set(p, avant); doc.Regenerate(); } catch { }
                    }
                }
                journal.Ligne("longueur totale " + LireMm("Longueur_Totale").ToString("0") + " mm, hauteur enveloppe " + LireMm("Hauteur_Enveloppe").ToString("0") + " mm");
                t.RollBack();
            }
        }

        void Enregistrer()
        {
            SaveAsOptions so = new SaveAsOptions();
            so.OverwriteExistingFile = true;
            so.Compact = true;
            so.MaximumBackups = 1;
            string temporaire = Path.Combine(Path.GetDirectoryName(sortie), Path.GetFileNameWithoutExtension(sortie) + "_build.rfa");
            doc.SaveAs(temporaire, so);
            doc.Close(false);
            try
            {
                if (File.Exists(sortie)) File.Delete(sortie);
                File.Move(temporaire, sortie);
            }
            catch (Exception ex)
            {
                journal.Ligne("remplacement ECHEC " + ex.Message + " — fichier temporaire " + temporaire);
                return;
            }
            FileInfo fi = new FileInfo(sortie);
            journal.Ligne("SAVED " + sortie + "  " + (fi.Length / 1024.0).ToString("0") + " Ko");
            foreach (string sauvegarde in Directory.GetFiles(Path.GetDirectoryName(sortie), Path.GetFileNameWithoutExtension(sortie) + ".0*.rfa"))
                try { File.Delete(sauvegarde); } catch { }
        }

        // ------------------------------------------------------------------ projet de contrôle
        void ChargerEtRaccorder()
        {
            if (string.IsNullOrEmpty(gabaritProjet) || !File.Exists(gabaritProjet))
            {
                journal.Ligne("projet test ignoré, gabarit absent : " + gabaritProjet);
                return;
            }
            Document projet = null;
            try
            {
                projet = rvt.NewProjectDocument(gabaritProjet);
                using (Transaction t = new Transaction(projet, "Raccorder CTA"))
                {
                    t.SetFailureHandlingOptions(Options(t));
                    t.Start();
                    Family famille;
                    bool ok = projet.LoadFamily(sortie, out famille);
                    journal.Ligne("chargement projet " + (ok ? "OK" : "ECHEC"));
                    FamilySymbol sym = projet.GetElement(famille.GetFamilySymbolIds().First()) as FamilySymbol;
                    sym.Activate();
                    Level niveau = new FilteredElementCollector(projet).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).First();
                    FamilyInstance inst = projet.Create.NewFamilyInstance(XYZ.Zero, sym, niveau, StructuralType.NonStructural);
                    projet.Regenerate();
                    Raccorder(projet, inst, niveau);
                    journal.Ligne("transaction projet " + t.Commit());
                }
                if (!string.IsNullOrEmpty(dossierTest))
                {
                    Directory.CreateDirectory(dossierTest);
                    Images(projet);
                    SaveAsOptions so = new SaveAsOptions();
                    so.OverwriteExistingFile = true;
                    so.MaximumBackups = 1;
                    string rvtTest = Path.Combine(dossierTest, "Test_raccordement_CTA_R" + rvt.VersionNumber + ".rvt");
                    projet.SaveAs(rvtTest, so);
                    journal.Ligne("projet test " + rvtTest);
                }
            }
            catch (Exception ex) { journal.Ligne("projet test ECHEC " + ex); }
            finally
            {
                if (projet != null) projet.Close(false);
            }
        }

        void Raccorder(Document p, FamilyInstance inst, Level niveau)
        {
            DuctType gaine = new FilteredElementCollector(p).OfClass(typeof(DuctType)).Cast<DuctType>()
                .FirstOrDefault(x => x.Shape == ConnectorProfileType.Rectangular);
            PipeType tube = new FilteredElementCollector(p).OfClass(typeof(PipeType)).Cast<PipeType>().FirstOrDefault();
            List<MechanicalSystemType> sysAir = new FilteredElementCollector(p).OfClass(typeof(MechanicalSystemType)).Cast<MechanicalSystemType>().ToList();
            List<PipingSystemType> sysEau = new FilteredElementCollector(p).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>().ToList();
            int nGaine = 0, nTube = 0, nElec = 0, connectes = 0;
            foreach (Connector c in inst.MEPModel.ConnectorManager.Connectors)
            {
                try
                {
                    XYZ dir = c.CoordinateSystem.BasisZ;
                    XYZ a = c.Origin;
                    XYZ b = a + dir * MmPied(c.Domain == Domain.DomainHvac ? 800 : 400);
                    string info = string.Format("({0:0},{1:0},{2:0}) mm dir ({3:0},{4:0},{5:0})",
                        PiedMm(a.X), PiedMm(a.Y), PiedMm(a.Z), dir.X, dir.Y, dir.Z);
                    if (c.Domain == Domain.DomainHvac && gaine != null)
                    {
                        nGaine++;
                        MEPSystemClassification cl = c.DuctSystemType == DuctSystemType.SupplyAir ? MEPSystemClassification.SupplyAir : MEPSystemClassification.ReturnAir;
                        MechanicalSystemType st = sysAir.FirstOrDefault(x => x.SystemClassification == cl) ?? sysAir.First();
                        Duct d = Duct.Create(p, st.Id, gaine.Id, niveau.Id, a, b);
                        d.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(c.Width);
                        d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(c.Height);
                        p.Regenerate();
                        Connector dc = Proche(d.ConnectorManager.Connectors, a);
                        if (Math.Abs(dc.Width - c.Width) > 1e-4)
                        {
                            d.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(c.Height);
                            d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(c.Width);
                            p.Regenerate();
                        }
                        dc.ConnectTo(c);
                        p.Regenerate();
                        if (c.IsConnected) connectes++;
                        journal.Ligne("gaine " + c.DuctSystemType + " " + c.Direction + " " + PiedMm(c.Width).ToString("0") + "×" + PiedMm(c.Height).ToString("0")
                            + " " + info + (c.IsConnected ? " RACCORDÉE" : " NON RACCORDÉE") + " système " + st.Name);
                    }
                    else if (c.Domain == Domain.DomainPiping && tube != null)
                    {
                        nTube++;
                        MEPSystemClassification cl = c.PipeSystemType == PipeSystemType.SupplyHydronic ? MEPSystemClassification.SupplyHydronic
                            : c.PipeSystemType == PipeSystemType.ReturnHydronic ? MEPSystemClassification.ReturnHydronic : MEPSystemClassification.Sanitary;
                        PipingSystemType st = sysEau.FirstOrDefault(x => x.SystemClassification == cl) ?? sysEau.First();
                        Pipe tu = Pipe.Create(p, st.Id, tube.Id, niveau.Id, a, b);
                        tu.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(c.Radius * 2);
                        p.Regenerate();
                        Connector tc = Proche(tu.ConnectorManager.Connectors, a);
                        tc.ConnectTo(c);
                        p.Regenerate();
                        if (c.IsConnected) connectes++;
                        journal.Ligne("tube " + c.PipeSystemType + " " + c.Direction + " DN " + PiedMm(c.Radius * 2).ToString("0")
                            + " " + info + (c.IsConnected ? " RACCORDÉ" : " NON RACCORDÉ") + " système " + st.Name);
                    }
                    else if (c.Domain == Domain.DomainElectrical)
                    {
                        nElec++;
                        journal.Ligne("électrique " + c.ElectricalSystemType + " " + info);
                    }
                }
                catch (Exception ex) { journal.Ligne("raccordement ECHEC : " + ex.Message); }
            }
            journal.Ligne("connecteurs : " + nGaine + " gaines, " + nTube + " tubes, " + nElec + " électrique ; raccordés " + connectes + "/" + (nGaine + nTube));
        }

        static Connector Proche(ConnectorSet set, XYZ point)
        {
            Connector meilleur = null;
            double d = double.MaxValue;
            foreach (Connector c in set)
            {
                double e = c.Origin.DistanceTo(point);
                if (e < d) { d = e; meilleur = c; }
            }
            return meilleur;
        }

        void Images(Document p)
        {
            List<ElementId> vues = new List<ElementId>();
            using (Transaction t = new Transaction(p, "Vues de contrôle"))
            {
                t.Start();
                ViewFamilyType vft = new FilteredElementCollector(p).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                    .First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                XYZ centre = new XYZ(MmPied(2600), 0, MmPied(800));
                vues.Add(Vue3D(p, vft, "CTA cote acces", centre, new XYZ(MmPied(5200), MmPied(6500), MmPied(2600))));
                vues.Add(Vue3D(p, vft, "CTA cote oppose", centre, new XYZ(MmPied(-4200), MmPied(-6200), MmPied(3600))));
                vues.Add(Vue3D(p, vft, "CTA toit", centre, new XYZ(MmPied(-2500), MmPied(3500), MmPied(7500))));
                t.Commit();
            }
            try
            {
                ImageExportOptions o = new ImageExportOptions();
                o.ExportRange = ExportRange.SetOfViews;
                o.SetViewsAndSheets(vues);
                o.FilePath = Path.Combine(dossierTest, "Apercu_R" + rvt.VersionNumber);
                o.ZoomType = ZoomFitType.FitToPage;
                o.PixelSize = 1800;
                o.FitDirection = FitDirectionType.Horizontal;
                o.HLRandWFViewsFileType = ImageFileType.PNG;
                o.ShadowViewsFileType = ImageFileType.PNG;
                o.ImageResolution = ImageResolution.DPI_150;
                p.ExportImage(o);
                journal.Ligne("images exportées");
            }
            catch (Exception ex) { journal.Ligne("images ECHEC " + ex.Message); }
        }

        bool ChargerPiquage(string fichier, out FamilySymbol symbole)
        {
            symbole = null;
            string chemin = Path.Combine(Path.GetDirectoryName(sortie), fichier);
            if (!File.Exists(chemin))
            {
                journal.Ligne("piquage introuvable " + chemin);
                return false;
            }
            try
            {
                Family fam;
                if (!doc.LoadFamily(chemin, out fam) || fam == null)
                {
                    journal.Ligne("chargement piquage ECHEC " + fichier);
                    return false;
                }
                foreach (ElementId id in fam.GetFamilySymbolIds())
                {
                    symbole = doc.GetElement(id) as FamilySymbol;
                    if (symbole != null) break;
                }
                if (symbole == null) return false;
                if (!symbole.IsActive) symbole.Activate();
                doc.Regenerate();
                journal.Ligne("piquage chargé " + fichier);
                return true;
            }
            catch (Exception ex)
            {
                journal.Ligne("chargement piquage ECHEC " + fichier + " : " + ex.Message);
                return false;
            }
        }

        static Parameter ParametreNomme(Element e, string nom)
        {
            foreach (Parameter p in e.Parameters)
            {
                if (p.Definition != null && p.Definition.Name == nom) return p;
            }
            return null;
        }

        void PoserPiquage(FamilySymbol symbole, string support, XYZ normal, string description,
            string largeur, string hauteur, string visibilite)
        {
            if (symbole == null) { journal.Ligne("connecteur sans symbole " + description); return; }
            try
            {
                PlanarFace face = FaceExtreme(support, normal);
                if (face == null) { journal.Ligne("connecteur sans face " + description); return; }
                BoundingBoxUV bb = face.GetBoundingBox();
                UV centreUv = new UV((bb.Min.U + bb.Max.U) / 2.0, (bb.Min.V + bb.Max.V) / 2.0);
                XYZ centre = face.Evaluate(centreUv);
                XYZ refDir = Math.Abs(normal.Z) > 0.9 ? XYZ.BasisX : XYZ.BasisZ;
                FamilyInstance inst = doc.FamilyCreate.NewFamilyInstance(face.Reference, centre, refDir, symbole);
                Parameter pVis = inst.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                if (pVis != null)
                    fm.AssociateElementParameterToFamilyParameter(pVis, parametres[visibilite]);
                else
                    journal.Ligne("visibilité piquage absente " + description);
                Parameter pL = ParametreNomme(inst, "Largeur_Piquage");
                Parameter pH = ParametreNomme(inst, "Hauteur_Piquage");
                if (pL != null) fm.AssociateElementParameterToFamilyParameter(pL, parametres[largeur]);
                if (pH != null) fm.AssociateElementParameterToFamilyParameter(pH, parametres[hauteur]);
                Parameter pD = ParametreNomme(inst, "Description_Piquage");
                if (pD != null && !pD.IsReadOnly) pD.Set(description);
                journal.Ligne("connecteur gaine OK " + description
                    + "  normale (" + normal.X.ToString("0") + "," + normal.Y.ToString("0") + "," + normal.Z.ToString("0") + ")"
                    + "  visibilité " + visibilite);
            }
            catch (Exception ex) { journal.Ligne("connecteur ECHEC " + description + " : " + ex.Message); }
        }

        ElementId Vue3D(Document p, ViewFamilyType vft, string nom, XYZ centre, XYZ decalage)
        {
            View3D v = View3D.CreateIsometric(p, vft.Id);
            v.Name = nom;
            XYZ oeil = centre + decalage;
            XYZ avant = (centre - oeil).Normalize();
            XYZ droite = avant.CrossProduct(XYZ.BasisZ).Normalize();
            XYZ haut = droite.CrossProduct(avant);
            v.SetOrientation(new ViewOrientation3D(oeil, haut, avant));
            v.DetailLevel = ViewDetailLevel.Fine;
            v.DisplayStyle = DisplayStyle.ShadingWithEdges;
            foreach (BuiltInCategory bic in new[] { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids, BuiltInCategory.OST_Cameras })
                try { v.SetCategoryHidden(new ElementId(bic), true); } catch { }
            return v.Id;
        }
    }

    // Famille face-based partagée : un connecteur de gaine dont la visibilité suit le type hôte.
    class ConstructeurPiquage
    {
        readonly Application rvt;
        readonly Journal journal;
        readonly string dossier;
        readonly string gabarit;

        public ConstructeurPiquage(Application rvt)
        {
            this.rvt = rvt;
            string job = Path.Combine(Path.GetDirectoryName(typeof(ConstructeurPiquage).Assembly.Location), "job.txt");
            string[] lignes = File.ReadAllLines(job);
            dossier = lignes[1];
            journal = new Journal(lignes[2]);
            AvalerAvertissements.Journal = journal;
            gabarit = lignes[3];
            try { File.Move(job, job + ".fait"); } catch { }
        }

        public void Executer()
        {
            try
            {
                Directory.CreateDirectory(dossier);
                Creer("CTA_Piquage_Entree.rfa", DuctSystemType.ReturnAir, FlowDirectionType.In, "Entrée gaine");
                Creer("CTA_Piquage_Sortie.rfa", DuctSystemType.SupplyAir, FlowDirectionType.Out, "Sortie gaine");
                journal.Ligne("DONE");
            }
            catch (Exception ex)
            {
                journal.Ligne("FATAL " + ex);
            }
        }

        void Creer(string fichier, DuctSystemType circuit, FlowDirectionType sens, string description)
        {
            Document doc = rvt.NewFamilyDocument(gabarit);
            FamilyManager fm = doc.FamilyManager;
            using (Transaction t = new Transaction(doc, "Piquage " + fichier))
            {
                t.Start();
                if (fm.CurrentType == null) fm.NewType(description);
                FamilyParameter largeur = fm.AddParameter("Largeur_Piquage", GroupTypeId.Geometry, SpecTypeId.Length, true);
                FamilyParameter hauteur = fm.AddParameter("Hauteur_Piquage", GroupTypeId.Geometry, SpecTypeId.Length, true);
                FamilyParameter desc = fm.AddParameter("Description_Piquage", GroupTypeId.IdentityData, SpecTypeId.String.Text, true);
                fm.Set(largeur, 800 / 304.8);
                fm.Set(hauteur, 345 / 304.8);
                fm.Set(desc, description);

                Parameter partage = doc.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_SHARED);
                if (partage != null && !partage.IsReadOnly) partage.Set(1);

                SketchPlane esquisse = PlanFace(doc);
                double lx = 400 / 304.8;
                double ly = 200 / 304.8;
                CurveArray contour = new CurveArray();
                XYZ a = new XYZ(-lx, -ly, 0), b = new XYZ(lx, -ly, 0), c = new XYZ(lx, ly, 0), d = new XYZ(-lx, ly, 0);
                contour.Append(Line.CreateBound(a, b));
                contour.Append(Line.CreateBound(b, c));
                contour.Append(Line.CreateBound(c, d));
                contour.Append(Line.CreateBound(d, a));
                CurveArrArray profil = new CurveArrArray();
                profil.Append(contour);
                Extrusion pad = doc.FamilyCreate.NewExtrusion(true, profil, esquisse, 10 / 304.8);
                try
                {
                    Parameter vis = pad.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                    if (vis != null && !vis.IsReadOnly) vis.Set(0);
                }
                catch { }

                doc.Regenerate();
                PlanarFace face = FacePlusZ(pad);
                if (face == null) throw new InvalidOperationException("face de piquage introuvable");
                ConnectorElement ce = ConnectorElement.CreateDuctConnector(doc, circuit, ConnectorProfileType.Rectangular, face.Reference);
                Parameter pw = ce.get_Parameter(BuiltInParameter.CONNECTOR_WIDTH);
                Parameter ph = ce.get_Parameter(BuiltInParameter.CONNECTOR_HEIGHT);
                if (pw != null) fm.AssociateElementParameterToFamilyParameter(pw, largeur);
                if (ph != null) fm.AssociateElementParameterToFamilyParameter(ph, hauteur);
                Parameter sensP = ce.get_Parameter(BuiltInParameter.RBS_DUCT_FLOW_DIRECTION_PARAM);
                if (sensP != null && !sensP.IsReadOnly) sensP.Set((int)sens);
                Parameter descP = ce.get_Parameter(BuiltInParameter.RBS_CONNECTOR_DESCRIPTION);
                if (descP != null) fm.AssociateElementParameterToFamilyParameter(descP, desc);
                t.Commit();
            }
            string chemin = Path.Combine(dossier, fichier);
            SaveAsOptions so = new SaveAsOptions();
            so.OverwriteExistingFile = true;
            so.Compact = true;
            doc.SaveAs(chemin, so);
            doc.Close(false);
            journal.Ligne("SAVED " + chemin);
        }

        static SketchPlane PlanFace(Document doc)
        {
            foreach (SketchPlane sp in new FilteredElementCollector(doc).OfClass(typeof(SketchPlane)).Cast<SketchPlane>())
            {
                try
                {
                    if (Math.Abs(sp.GetPlane().Normal.Z) > 0.9) return sp;
                }
                catch { }
            }
            return SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));
        }

        static PlanarFace FacePlusZ(Extrusion pad)
        {
            Options o = new Options();
            o.ComputeReferences = true;
            PlanarFace meilleur = null;
            double z = double.MinValue;
            foreach (GeometryObject go in pad.get_Geometry(o))
            {
                Solid s = go as Solid;
                if (s == null) continue;
                foreach (Face f in s.Faces)
                {
                    PlanarFace pf = f as PlanarFace;
                    if (pf == null || pf.FaceNormal.Z < 0.9) continue;
                    if (pf.Origin.Z > z) { z = pf.Origin.Z; meilleur = pf; }
                }
            }
            return meilleur;
        }
    }
}
