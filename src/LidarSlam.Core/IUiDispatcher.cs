namespace LidarSlam.Core;

internal interface IUiDispatcher
{
    void Post(Action action);
}
