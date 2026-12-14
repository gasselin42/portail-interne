# Checklist de la phase 2.6 — Calendriers de fériés partagés

Référence produit : [PROJET.md](../PROJET.md) §5.7, §6, §7, §8, §9 (R12, R14, R15, R29).

Stack figée : **ASP.NET Core Web API + React + SQLite**.  
Coche au fur et à mesure. Le code n’est fourni que sur demande.

**Quand :** après la phase 3.5 (numérotée 2.6 parce qu’elle prolonge les sites et les fériés de la phase 2.5).

**Objectif :** 50 succursales au Québec = une seule liste de fériés, saisie une seule fois, valable toutes les années.

## Préparation

- [ ] Relire R12, R14, R15 et le fonctionnement actuel : `Holiday` = une date fixe par site, lue à un seul endroit (`EffectiveScheduleService`)
- [ ] Comprendre le principe (le même que les séries de la phase 3.5) : on stocke des **règles**, on calcule les dates de chaque année
- [ ] Figer les sortes de règles :
  - [ ] **Date fixe** (1er janvier, 24 juin, 25 décembre)
  - [ ] **N-ième jour de la semaine du mois** (1er lundi de septembre, 2e lundi d’octobre ; « dernier » possible)
  - [ ] **Par rapport à Pâques** (Vendredi saint = Pâques − 2, lundi de Pâques = Pâques + 1)
  - [ ] **Jour de la semaine avant une date** (le lundi qui précède le 25 mai)
  - [ ] **Date unique** (une seule année : funérailles nationales, fermeture exceptionnelle)
- [ ] Figer le **report** par règle : si la date tombe un samedi ou un dimanche → aucun report, vendredi d’avant ou lundi d’après (Québec : 24 juin et 1er juillet un dimanche → lundi)
- [ ] Découvrir le calcul de la date de Pâques (algorithme grégorien de Meeus / Butcher)
- [ ] Figer comment **le passé ne bouge jamais** : modifier une règle la coupe à aujourd’hui (ancienne version jusqu’à hier, nouvelle à partir d’aujourd’hui), comme « cette occurrence et les suivantes » en phase 3.5 ; idem quand un site change de calendrier

## Backend (API)

- [ ] 1. Modèles `HolidayCalendar` (nom) et `HolidayRule` (calendrier **ou** site propriétaire, nom, sorte, paramètres, report, `ValidFrom`, `ValidTo?`) + migration
- [ ] 2. Rattachement d’un site à un calendrier, avec date d’entrée en vigueur (historique conservé pour le passé)
- [ ] 3. Exceptions d’un site : **règle propre au site** (férié local) et **règle du calendrier ignorée** par ce site (succursale ouverte ce jour-là ; au Québec, lundi de Pâques à la place du Vendredi saint)
- [ ] 4. Service de **calcul des fériés** d’un site sur une période : règles du calendrier valides à cette date − règles ignorées + règles du site, report appliqué
  - [ ] Deux règles qui donnent la même date : un seul férié (pas de doublon)
  - [ ] Un férié reporté sur un autre férié : à figer (décalé encore d’un jour ouvrable, ou fusionné)
- [ ] 5. `EffectiveScheduleService` lit ce service au lieu de la table `Holiday` (calendrier, libre / occupé, conflits de meetings, comptage des congés en profitent tous)
- [ ] 6. Migration des données : calendrier « Québec » créé avec ses règles, site de Montréal rattaché ; chaque férié actuel qui correspond à une règle disparaît, les autres deviennent des **dates uniques** du site ; table `Holiday` supprimée
- [ ] 7. Admin global : CRUD calendriers et règles ; aperçu des dates calculées pour une année donnée
- [ ] 8. Admin du site : choisir le calendrier de son site, ignorer une règle, ajouter une règle propre au site
- [ ] 9. Autorisation : calendriers = Admin global ; exceptions = Admin du site (son site) ou Admin global (R23)
- [ ] 10. Congés déjà approuvés : un férié ajouté dans le futur réduit leur nombre de jours (déjà le cas, le comptage passe par l’horaire effectif) ; vérifier que le solde affiché suit

## Frontend (React)

- [ ] 11. Écran Admin global **Calendriers de fériés** : liste des calendriers, règles de chacun (une phrase en clair : « 1er lundi de septembre », « Pâques − 2 jours », « 24 juin, reporté au lundi si dimanche »), aperçu des dates d’une année
- [ ] 12. Formulaire de règle : les champs changent selon la sorte choisie ; aperçu des 3 prochaines dates pendant la saisie
- [ ] 13. `SitePage` : choix du calendrier ; fériés de l’année avec leur **origine** (calendrier / site) ; bouton « Ignorer pour ce site » ; ajout d’une règle propre au site
- [ ] 14. `HolidaysSection` et `HolidayDialog` adaptés : une date unique reste possible pour un férié d’une seule année

## Validation manuelle

- [ ] Deux sites rattachés à « Québec » : mêmes fériés, saisis une seule fois
- [ ] Vendredi saint 2027 = 26 mars (Pâques le 28 mars), sans rien saisir
- [ ] Journée nationale des patriotes : 24 mai 2027, 22 mai 2028
- [ ] 24 juin et 1er juillet 2029 (dimanches) : chômés le lundi 25 juin et le lundi 2 juillet
- [ ] Site qui ignore le Vendredi saint et ajoute le lundi de Pâques : seul le lundi est chômé, les autres sites ne changent pas
- [ ] Règle modifiée aujourd’hui : les fériés passés et les congés déjà pris gardent leur nombre de jours
- [ ] Site qui change de calendrier : ses fériés passés restent ceux de l’ancien calendrier
- [ ] Après la migration, le calendrier de Montréal est identique à avant
- [ ] Un Admin de site ne peut pas modifier le calendrier « Québec » partagé

## Bonus

- [ ] Modèles de calendriers prêts à importer (Québec, Ontario, France)
- [ ] Séries mensuelles « le 2e mardi du mois » / « le dernier vendredi du mois » (bonus repris de la phase 3.5) : **un seul calcul** du n-ième jour de la semaine d’un mois, partagé par les fériés et `RecurrenceExpander` ; réglage dans `RecurrenceFields` (« le 14 » ou « le 2e lundi ») et aperçu en clair
- [ ] Tests API : règles (Pâques sur plusieurs années, report, « lundi avant le 25 mai »), coupe d’une règle, exceptions de site

## Notes / blocages

_(À remplir au fil de l’eau)_

- Idée (2026-12-04) : chaîne de 50 succursales au Québec = fériés identiques, aujourd’hui saisis site par site et année par année
