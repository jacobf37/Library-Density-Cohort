//  Authors:  Robert M. Scheller, James B. Domingo


namespace Landis.Library.DensityCohorts
{
    /// The biomass cohorts for a particular species at a site.
    /// </summary>
    public interface ISpeciesCohorts
         : System.Collections.Generic.IEnumerable<ICohort>
    //:Landis.Library.Cohorts.ISpeciesCohorts<Landis.Library.DensityCohorts.ICohort>, Landis.Library.BiomassCohorts.ISpeciesCohorts, Landis.Library.Cohorts.ISpeciesCohorts<Landis.Library.BiomassCohorts.ICohort>    
    {
        int TotalBiomass { get; }

        int Count { get; }

        Landis.Core.ISpecies Species { get; }

        bool IsMaturePresent { get; }
        
    }
    
}
